using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Advances;

public sealed record AdvanceDto(
    Guid Id,
    Guid EventId,
    Guid MemberId,
    string MemberName,
    Guid ReceivedByMemberId,
    string ReceivedByName,
    AdvanceType Type,
    decimal Amount,
    PaymentMethod PaymentMethod,
    DateOnly Date,
    string? Reference,
    string? Notes,
    IReadOnlyList<ReceiptDto> Receipts,
    DateTimeOffset CreatedAt,
    ulong RowVersion);

/// <param name="ReceivedByMemberId">Who holds the cash (treasurer). Defaults to the calling organizer.</param>
/// <param name="Id">Optional client-generated id (idempotent create).</param>
/// <param name="RowVersion">Required for safe updates: the version the client edited.</param>
public sealed record SaveAdvanceRequest(
    Guid MemberId,
    decimal Amount,
    DateOnly Date,
    Guid? ReceivedByMemberId = null,
    AdvanceType Type = AdvanceType.Contribution,
    PaymentMethod PaymentMethod = PaymentMethod.Cash,
    string? Reference = null,
    string? Notes = null,
    Guid? Id = null,
    ulong? RowVersion = null);

public interface IAdvanceService
{
    Task<IReadOnlyList<AdvanceDto>> ListAsync(Guid eventId, CancellationToken ct = default);
    Task<AdvanceDto> GetAsync(Guid eventId, Guid advanceId, CancellationToken ct = default);
    Task<AdvanceDto> CreateAsync(Guid eventId, SaveAdvanceRequest request, CancellationToken ct = default);
    Task<AdvanceDto> UpdateAsync(Guid eventId, Guid advanceId, SaveAdvanceRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid eventId, Guid advanceId, CancellationToken ct = default);
}

/// <summary>Advances (up-front fund collection). Only organizers manage the fund.</summary>
internal sealed class AdvanceService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    IValidator<SaveAdvanceRequest> validator) : IAdvanceService
{
    public async Task<IReadOnlyList<AdvanceDto>> ListAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);
        var rows = await Query(db).Where(a => a.EventId == eventId)
            .OrderByDescending(a => a.Date).ThenByDescending(a => a.CreatedAt).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<AdvanceDto> GetAsync(Guid eventId, Guid advanceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);
        var advance = await Query(db).FirstOrDefaultAsync(a => a.Id == advanceId && a.EventId == eventId, ct)
                      ?? throw new NotFoundException("Advance", advanceId);
        return ToDto(advance);
    }

    public async Task<AdvanceDto> CreateAsync(Guid eventId, SaveAdvanceRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSpending();

        if (request.Id is { } clientId && await db.Advances.IgnoreQueryFilters().AnyAsync(a => a.Id == clientId, ct))
            return await GetExistingAsync(db, eventId, clientId, ct);

        var receivedBy = await ResolveReceiverAsync(db, ctx, request.ReceivedByMemberId, ct);
        await EnsureActiveMemberAsync(db, eventId, request.MemberId, ct);

        var advance = new Advance { Id = request.Id ?? Guid.CreateVersion7(), EventId = eventId };
        Apply(advance, request, receivedBy);
        db.Advances.Add(advance);
        await db.SaveChangesAsync(ct);

        return await GetExistingAsync(db, eventId, advance.Id, ct);
    }

    public async Task<AdvanceDto> UpdateAsync(Guid eventId, Guid advanceId, SaveAdvanceRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSpending();

        var advance = await db.Advances.FirstOrDefaultAsync(a => a.Id == advanceId && a.EventId == eventId, ct)
                      ?? throw new NotFoundException("Advance", advanceId);
        Concurrency.EnsureVersion(advance, request.RowVersion);

        var receivedBy = await ResolveReceiverAsync(db, ctx, request.ReceivedByMemberId ?? advance.ReceivedByMemberId, ct);
        if (request.MemberId != advance.MemberId) await EnsureActiveMemberAsync(db, eventId, request.MemberId, ct);

        Apply(advance, request, receivedBy);
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, advance.Id, ct);
    }

    public async Task DeleteAsync(Guid eventId, Guid advanceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSpending();
        var advance = await db.Advances.FirstOrDefaultAsync(a => a.Id == advanceId && a.EventId == eventId, ct)
                      ?? throw new NotFoundException("Advance", advanceId);
        db.Advances.Remove(advance);
        await db.SaveChangesAsync(ct);
    }

    private static void Apply(Advance advance, SaveAdvanceRequest r, Guid receivedBy)
    {
        advance.MemberId = r.MemberId;
        advance.ReceivedByMemberId = receivedBy;
        advance.Type = r.Type;
        advance.Amount = r.Amount;
        advance.PaymentMethod = r.PaymentMethod;
        advance.Date = r.Date;
        advance.Reference = r.Reference?.Trim();
        advance.Notes = r.Notes?.Trim();
    }

    private static async Task<Guid> ResolveReceiverAsync(IAppDbContext db, EventAccessContext ctx, Guid? requested, CancellationToken ct)
    {
        if (requested is { } id)
        {
            await EnsureActiveMemberAsync(db, ctx.Event.Id, id, ct);
            return id;
        }
        if (ctx.MemberId is { } me) return me;

        return await db.EventMembers
                   .Where(m => m.EventId == ctx.Event.Id && m.Role == MemberRole.Organizer && m.IsActive)
                   .Select(m => (Guid?)m.Id).FirstOrDefaultAsync(ct)
               ?? throw new DomainException("Specify who received the money.");
    }

    private static async Task EnsureActiveMemberAsync(IAppDbContext db, Guid eventId, Guid memberId, CancellationToken ct)
    {
        if (!await db.EventMembers.AnyAsync(m => m.Id == memberId && m.EventId == eventId && m.IsActive, ct))
            throw new DomainException("The selected member is not an active member of this event.");
    }

    private static async Task<AdvanceDto> GetExistingAsync(IAppDbContext db, Guid eventId, Guid id, CancellationToken ct)
    {
        var a = await Query(db).FirstOrDefaultAsync(x => x.Id == id && x.EventId == eventId, ct)
                ?? throw new ConflictException("An advance with this id already exists in another event or was deleted.");
        return ToDto(a);
    }

    private static IQueryable<Advance> Query(IAppDbContext db) =>
        db.Advances.AsNoTracking()
            .Include(a => a.Member).Include(a => a.ReceivedByMember).Include(a => a.Receipts)
            .IgnoreQueryFilters().Where(a => !a.IsDeleted); // keep soft-deleted members resolvable

    private static AdvanceDto ToDto(Advance a) => new(
        a.Id, a.EventId, a.MemberId, a.Member?.DisplayName ?? "?", a.ReceivedByMemberId, a.ReceivedByMember?.DisplayName ?? "?",
        a.Type, a.Amount, a.PaymentMethod, a.Date, a.Reference, a.Notes, a.Receipts.ToDtos(), a.CreatedAt, a.RowVersion);
}

public sealed class SaveAdvanceValidator : AbstractValidator<SaveAdvanceRequest>
{
    public SaveAdvanceValidator()
    {
        RuleFor(x => x.MemberId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(18, 2, true);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.Reference).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}
