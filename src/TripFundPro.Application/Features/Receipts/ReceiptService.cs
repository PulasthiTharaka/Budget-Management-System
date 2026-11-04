using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Receipts;

public interface IReceiptService
{
    Task<ReceiptDto> UploadAsync(Guid eventId, UploadReceiptRequest request, CancellationToken ct = default);
    Task<ReceiptFile> OpenAsync(Guid eventId, Guid receiptId, CancellationToken ct = default);
    Task DeleteAsync(Guid eventId, Guid receiptId, CancellationToken ct = default);
}

/// <summary>
/// Receipt / bill uploads. Files are size-limited, restricted to images and PDFs, and checked by their magic bytes
/// (not just the declared content type) before they reach storage.
/// </summary>
internal sealed class ReceiptService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    ICurrentUser currentUser,
    IFileStorage storage) : IReceiptService
{
    public const long MaxFileBytes = 10 * 1024 * 1024;

    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
        ["image/heic"] = ".heic",
        ["application/pdf"] = ".pdf",
    };

    public async Task<ReceiptDto> UploadAsync(Guid eventId, UploadReceiptRequest request, CancellationToken ct = default)
    {
        if (request.Length <= 0) throw new DomainException("The file is empty.");
        if (request.Length > MaxFileBytes) throw new DomainException($"Receipts can be at most {MaxFileBytes / 1024 / 1024} MB.");
        if (!AllowedTypes.TryGetValue(request.ContentType, out var extension))
            throw new DomainException("Only JPEG, PNG, WEBP, HEIC images and PDF files are accepted.");

        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        if (request.Id is { } clientId &&
            await db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.Id == clientId && r.EventId == eventId, ct) is { } dup)
            return dup.ToDto();

        await EnsureCanAttachAsync(db, ctx, request.Target, request.TargetId, ct);

        // Buffer (max 10 MB) so the signature can be inspected on non-seekable streams (e.g. Blazor InputFile).
        using var buffer = new MemoryStream();
        await request.Content.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxFileBytes) throw new DomainException("The file is too large.");
        if (!SignatureMatches(buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 16)), request.ContentType))
            throw new DomainException("The file content does not match its type.");
        buffer.Position = 0;

        var receipt = new ReceiptAttachment
        {
            Id = request.Id ?? Guid.CreateVersion7(),
            EventId = eventId,
            Target = request.Target,
            ExpenseId = request.Target == ReceiptTarget.Expense ? request.TargetId : null,
            AdvanceId = request.Target == ReceiptTarget.Advance ? request.TargetId : null,
            SettlementId = request.Target == ReceiptTarget.Settlement ? request.TargetId : null,
            FileName = SanitizeFileName(request.FileName, extension),
            ContentType = request.ContentType.ToLowerInvariant(),
            SizeBytes = buffer.Length,
            StorageKey = string.Empty,
        };
        receipt.StorageKey = $"{eventId:N}/{receipt.Id:N}{extension}";

        await storage.SaveAsync(receipt.StorageKey, buffer, receipt.ContentType, ct);
        try
        {
            db.Receipts.Add(receipt);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(receipt.StorageKey, CancellationToken.None); // don't leave orphan blobs
            throw;
        }

        return receipt.ToDto();
    }

    public async Task<ReceiptFile> OpenAsync(Guid eventId, Guid receiptId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);
        var receipt = await db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.Id == receiptId && r.EventId == eventId, ct)
                      ?? throw new NotFoundException("Receipt", receiptId);

        var stream = await storage.OpenReadAsync(receipt.StorageKey, ct) ?? throw new NotFoundException("Receipt file", receiptId);
        return new ReceiptFile(stream, receipt.ContentType, receipt.FileName);
    }

    public async Task DeleteAsync(Guid eventId, Guid receiptId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();
        var receipt = await db.Receipts.FirstOrDefaultAsync(r => r.Id == receiptId && r.EventId == eventId, ct)
                      ?? throw new NotFoundException("Receipt", receiptId);
        if (!ctx.IsOrganizer && receipt.CreatedBy != currentUser.UserId)
            throw new ForbiddenException("Only organizers or the uploader can remove a receipt.");

        // Soft delete only: the blob is kept so the audit trail stays verifiable. A retention job can purge later.
        db.Receipts.Remove(receipt);
        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureCanAttachAsync(IAppDbContext db, EventAccessContext ctx, ReceiptTarget target, Guid targetId, CancellationToken ct)
    {
        Guid[] owners = target switch
        {
            ReceiptTarget.Expense => await db.Expenses.Where(e => e.Id == targetId && e.EventId == ctx.Event.Id)
                .Select(e => new[] { e.PayerMemberId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Expense", targetId),
            ReceiptTarget.Advance => await db.Advances.Where(a => a.Id == targetId && a.EventId == ctx.Event.Id)
                .Select(a => new[] { a.MemberId, a.ReceivedByMemberId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Advance", targetId),
            ReceiptTarget.Settlement => await db.Settlements.Where(s => s.Id == targetId && s.EventId == ctx.Event.Id)
                .Select(s => new[] { s.FromMemberId, s.ToMemberId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Settlement", targetId),
            _ => throw new DomainException("Unknown receipt target."),
        };

        if (!ctx.IsOrganizer && (ctx.MemberId is null || !owners.Contains(ctx.MemberId.Value)))
            throw new ForbiddenException("You can only attach receipts to your own entries.");
    }

    private static bool SignatureMatches(ReadOnlySpan<byte> head, string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
        "image/png" => head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "application/pdf" => head.StartsWith("%PDF-"u8),
        "image/webp" => head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8),
        "image/heic" => head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8),
        _ => false,
    };

    private static string SanitizeFileName(string fileName, string extension)
    {
        var name = Path.GetFileNameWithoutExtension(Path.GetFileName(fileName ?? ""));
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' or '.').ToArray()).Trim();
        if (safe.Length == 0) safe = "receipt";
        if (safe.Length > 100) safe = safe[..100];
        return safe + extension;
    }
}
