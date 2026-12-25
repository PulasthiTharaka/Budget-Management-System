using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;

namespace TripFundPro.Application.Features.PaymentDetails;

public interface IPaymentDetailService
{
    /// <summary>The caller's own payout details, shown in every event they belong to.</summary>
    Task<IReadOnlyList<PaymentDetailDto>> ListMineAsync(CancellationToken ct = default);
    Task<PaymentDetailDto> SaveMineAsync(Guid? detailId, SavePaymentDetailRequest request, CancellationToken ct = default);
    Task DeleteMineAsync(Guid detailId, CancellationToken ct = default);

    /// <summary>Payout details of every member of an event, for the settle-up screen.</summary>
    Task<IReadOnlyList<MemberPaymentDetailsDto>> ListForEventAsync(Guid eventId, CancellationToken ct = default);

    /// <summary>Organizer: details for a member who has no account. Members with an account manage their own.</summary>
    Task<PaymentDetailDto> SaveForMemberAsync(Guid eventId, Guid memberId, Guid? detailId, SavePaymentDetailRequest request, CancellationToken ct = default);
    Task DeleteForMemberAsync(Guid eventId, Guid memberId, Guid detailId, CancellationToken ct = default);

    Task<PaymentDetailDto> UploadQrCodeAsync(Guid detailId, UploadQrCodeRequest request, CancellationToken ct = default);
    Task<FileStreamContent> OpenQrCodeAsync(Guid detailId, CancellationToken ct = default);
}

/// <summary>
/// Where members want to be paid. Details are private to the owner and the people who share an event with them;
/// anyone else gets a 404, exactly as for events.
/// </summary>
internal sealed class PaymentDetailService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    ICurrentUser currentUser,
    IFileStorage storage,
    IValidator<SavePaymentDetailRequest> validator) : IPaymentDetailService
{
    public const long MaxQrBytes = 2 * 1024 * 1024;
    public const int MaxDetailsPerOwner = 10;

    private static readonly Dictionary<string, string> QrTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["image/webp"] = ".webp",
    };

    public async Task<IReadOnlyList<PaymentDetailDto>> ListMineAsync(CancellationToken ct = default)
    {
        var userId = RequireUser();
        await using var db = await dbFactory.CreateAsync(ct);
        var rows = await db.PaymentDetails.AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.IsPreferred).ThenBy(p => p.Label)
            .ToListAsync(ct);
        return rows.Select(p => p.ToDto()).ToList();
    }

    public async Task<PaymentDetailDto> SaveMineAsync(Guid? detailId, SavePaymentDetailRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        var userId = RequireUser();
        await using var db = await dbFactory.CreateAsync(ct);
        return await SaveAsync(db, detailId, request, userId, null, ct);
    }

    public async Task DeleteMineAsync(Guid detailId, CancellationToken ct = default)
    {
        var userId = RequireUser();
        await using var db = await dbFactory.CreateAsync(ct);
        var detail = await db.PaymentDetails.FirstOrDefaultAsync(p => p.Id == detailId && p.UserId == userId, ct)
                     ?? throw new NotFoundException("Payment detail", detailId);
        db.PaymentDetails.Remove(detail);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<MemberPaymentDetailsDto>> ListForEventAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);
        var members = await db.EventMembers.AsNoTracking().Where(m => m.EventId == eventId)
            .OrderBy(m => m.DisplayName).ToListAsync(ct);
        var details = await LoadForMembersAsync(db, members, ct);

        return members.Select(m => new MemberPaymentDetailsDto(
                m.Id, m.DisplayName, m.UserId is not null,
                details.GetValueOrDefault(m.Id, [])))
            .ToList();
    }

    public async Task<PaymentDetailDto> SaveForMemberAsync(
        Guid eventId, Guid memberId, Guid? detailId, SavePaymentDetailRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        if (ctx.Event.IsLocked) throw new DomainException("Closed or cancelled events cannot be edited.");
        var member = await RequireGuestMemberAsync(db, eventId, memberId, ct);
        return await SaveAsync(db, detailId, request, null, member.Id, ct);
    }

    public async Task DeleteForMemberAsync(Guid eventId, Guid memberId, Guid detailId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireOrganizerAsync(db, eventId, ct);
        await RequireGuestMemberAsync(db, eventId, memberId, ct);
        var detail = await db.PaymentDetails.FirstOrDefaultAsync(p => p.Id == detailId && p.EventMemberId == memberId, ct)
                     ?? throw new NotFoundException("Payment detail", detailId);
        db.PaymentDetails.Remove(detail);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PaymentDetailDto> UploadQrCodeAsync(Guid detailId, UploadQrCodeRequest request, CancellationToken ct = default)
    {
        if (request.Length > MaxQrBytes) throw new DomainException("QR code images can be at most 2 MB.");
        if (!QrTypes.TryGetValue(request.ContentType, out var extension))
            throw new DomainException("QR codes must be PNG, JPEG or WEBP images.");

        await using var db = await dbFactory.CreateAsync(ct);
        var detail = await db.PaymentDetails.FirstOrDefaultAsync(p => p.Id == detailId, ct)
                     ?? throw new NotFoundException("Payment detail", detailId);
        await EnsureCanEditAsync(db, detail, ct);

        await using var buffer = await FileSignatures.BufferAndVerifyAsync(request.Content, request.ContentType, MaxQrBytes, ct);
        var oldKey = detail.QrStorageKey;
        // A fresh key per upload, so a cached old image is never served for the new one.
        var key = $"payment-details/{detail.Id:N}-{Guid.CreateVersion7():N}{extension}";

        await storage.SaveAsync(key, buffer, request.ContentType.ToLowerInvariant(), ct);
        try
        {
            detail.QrStorageKey = key;
            detail.QrContentType = request.ContentType.ToLowerInvariant();
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (oldKey is not null) await storage.DeleteAsync(oldKey, CancellationToken.None);
        return detail.ToDto();
    }

    public async Task<FileStreamContent> OpenQrCodeAsync(Guid detailId, CancellationToken ct = default)
    {
        var userId = RequireUser();
        await using var db = await dbFactory.CreateAsync(ct);
        var detail = await db.PaymentDetails.AsNoTracking().FirstOrDefaultAsync(p => p.Id == detailId, ct);
        if (detail is null || detail.QrStorageKey is null || !await CanViewAsync(db, detail, userId, ct))
            throw new NotFoundException("QR code", detailId);

        var stream = await storage.OpenReadAsync(detail.QrStorageKey, ct) ?? throw new NotFoundException("QR code", detailId);
        return new FileStreamContent(stream, detail.QrContentType ?? "image/png", $"{detail.Label}-qr");
    }

    /// <summary>
    /// Payout details for a set of members: account-level details for members with an account, member-level ones for
    /// the rest. Shared with the settle-up screen and sync.
    /// </summary>
    internal static async Task<Dictionary<Guid, IReadOnlyList<PaymentDetailDto>>> LoadForMembersAsync(
        IAppDbContext db, IReadOnlyCollection<EventMember> members, CancellationToken ct)
    {
        var userIds = members.Where(m => m.UserId is not null).Select(m => m.UserId!).Distinct().ToList();
        var memberIds = members.Select(m => m.Id).ToList();

        var rows = await db.PaymentDetails.AsNoTracking()
            .Where(p => (p.UserId != null && userIds.Contains(p.UserId)) ||
                        (p.EventMemberId != null && memberIds.Contains(p.EventMemberId.Value)))
            .OrderByDescending(p => p.IsPreferred).ThenBy(p => p.Label)
            .ToListAsync(ct);

        return members.ToDictionary(
            m => m.Id,
            m => (IReadOnlyList<PaymentDetailDto>)rows
                .Where(p => m.UserId is not null ? p.UserId == m.UserId : p.EventMemberId == m.Id)
                .Select(p => p.ToDto())
                .ToList());
    }

    private async Task<PaymentDetailDto> SaveAsync(
        IAppDbContext db, Guid? detailId, SavePaymentDetailRequest r, string? userId, Guid? memberId, CancellationToken ct)
    {
        var owned = db.PaymentDetails.Where(p => userId != null ? p.UserId == userId : p.EventMemberId == memberId);
        PaymentDetail detail;

        if (detailId is { } id)
        {
            detail = await owned.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Payment detail", id);
            Concurrency.EnsureVersion(detail, r.RowVersion);
        }
        else
        {
            // Idempotent replay of an offline create.
            if (r.Id is { } clientId && await db.PaymentDetails.IgnoreQueryFilters().AnyAsync(p => p.Id == clientId, ct))
            {
                var existing = await owned.AsNoTracking().FirstOrDefaultAsync(p => p.Id == clientId, ct)
                               ?? throw new ConflictException("A payment detail with this id already exists or was deleted.");
                return existing.ToDto();
            }

            if (await owned.CountAsync(ct) >= MaxDetailsPerOwner)
                throw new DomainException($"You can save at most {MaxDetailsPerOwner} payment details.");

            detail = new PaymentDetail
            {
                Id = r.Id ?? Guid.CreateVersion7(),
                UserId = userId,
                EventMemberId = memberId,
                Label = r.Label.Trim(),
                AccountIdentifier = r.AccountIdentifier.Trim(),
            };
            db.PaymentDetails.Add(detail);
        }

        detail.SetAccount(r.Type, r.AccountIdentifier);
        detail.Label = r.Label.Trim();
        detail.AccountName = Clean(r.AccountName);
        detail.BankName = Clean(r.BankName);
        detail.BranchOrSwift = Clean(r.BranchOrSwift);
        detail.Notes = Clean(r.Notes);
        detail.IsPreferred = r.IsPreferred;

        // At most one preferred entry per owner.
        if (r.IsPreferred)
        {
            var others = await owned.Where(p => p.IsPreferred && p.Id != detail.Id).ToListAsync(ct);
            foreach (var other in others) other.IsPreferred = false;
        }

        await db.SaveChangesAsync(ct);
        return detail.ToDto();
    }

    private async Task EnsureCanEditAsync(IAppDbContext db, PaymentDetail detail, CancellationToken ct)
    {
        var userId = RequireUser();
        if (detail.UserId is not null)
        {
            if (detail.UserId != userId) throw new NotFoundException("Payment detail", detail.Id);
            return;
        }

        var eventId = await db.EventMembers.Where(m => m.Id == detail.EventMemberId).Select(m => m.EventId).FirstAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        if (!ctx.IsOrganizer) throw new ForbiddenException("Only organizers can change payment details of members without an account.");
    }

    /// <summary>Owner, or someone who is an active member of an event the owner is part of.</summary>
    private async Task<bool> CanViewAsync(IAppDbContext db, PaymentDetail detail, string userId, CancellationToken ct)
    {
        if (detail.UserId == userId || currentUser.IsAdmin) return true;

        var myEvents = db.EventMembers.Where(m => m.UserId == userId && m.IsActive).Select(m => m.EventId);
        return detail.UserId is not null
            ? await db.EventMembers.AnyAsync(m => m.UserId == detail.UserId && myEvents.Contains(m.EventId), ct)
            : await db.EventMembers.AnyAsync(m => m.Id == detail.EventMemberId && myEvents.Contains(m.EventId), ct);
    }

    private static async Task<EventMember> RequireGuestMemberAsync(IAppDbContext db, Guid eventId, Guid memberId, CancellationToken ct)
    {
        var member = await db.EventMembers.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId && m.EventId == eventId, ct)
                     ?? throw new NotFoundException("Member", memberId);
        if (member.UserId is not null)
            throw new DomainException($"{member.DisplayName} has an account and manages their own payment details.");
        return member;
    }

    private string RequireUser() => currentUser.UserId ?? throw new ForbiddenException("Authentication required.");

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
