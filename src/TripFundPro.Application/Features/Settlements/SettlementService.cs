using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;

namespace TripFundPro.Application.Features.Settlements;

public interface ISettlementService
{
    /// <summary>Per-member balances plus the minimal set of transfers that squares everyone.</summary>
    Task<BalanceSheetDto> GetBalanceSheetAsync(Guid eventId, CancellationToken ct = default);
    Task<IReadOnlyList<SettlementDto>> ListAsync(Guid eventId, CancellationToken ct = default);
    Task<SettlementDto> RecordAsync(Guid eventId, RecordSettlementRequest request, CancellationToken ct = default);
    Task<SettlementDto> MarkPaidAsync(Guid eventId, Guid settlementId, MarkSettlementPaidRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid eventId, Guid settlementId, CancellationToken ct = default);
}

internal sealed class SettlementService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    ICurrentUser currentUser,
    TimeProvider clock,
    IValidator<RecordSettlementRequest> validator) : ISettlementService
{
    public async Task<BalanceSheetDto> GetBalanceSheetAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);
        return new BalanceSheetDto(eventId, ctx.Event.Currency, ledger.TotalSpent, ledger.TotalCollected,
            ledger.BalanceDtos(), ledger.TransferDtos());
    }

    public async Task<IReadOnlyList<SettlementDto>> ListAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);
        var rows = await Query(db).Where(s => s.EventId == eventId)
            .OrderBy(s => s.IsSettled).ThenByDescending(s => s.CreatedAt).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<SettlementDto> RecordAsync(Guid eventId, RecordSettlementRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        if (!ctx.IsOrganizer && ctx.MemberId != request.FromMemberId && ctx.MemberId != request.ToMemberId)
            throw new ForbiddenException("You can only record payments you sent or received.");

        if (request.Id is { } clientId && await db.Settlements.IgnoreQueryFilters().AnyAsync(s => s.Id == clientId, ct))
            return await GetExistingAsync(db, eventId, clientId, ct);

        int found = await db.EventMembers.CountAsync(m =>
            m.EventId == eventId && (m.Id == request.FromMemberId || m.Id == request.ToMemberId), ct);
        if (found != 2) throw new DomainException("Both members must belong to this event.");

        var settlement = new Settlement
        {
            Id = request.Id ?? Guid.CreateVersion7(),
            EventId = eventId,
            FromMemberId = request.FromMemberId,
            ToMemberId = request.ToMemberId,
            Amount = request.Amount,
            IsSettled = request.IsSettled,
            SettledDate = request.IsSettled ? request.SettledDate ?? Today() : null,
            PaymentMethod = request.PaymentMethod,
            PaymentReference = request.PaymentReference?.Trim(),
            Notes = request.Notes?.Trim(),
        };
        db.Settlements.Add(settlement);
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, settlement.Id, ct);
    }

    public async Task<SettlementDto> MarkPaidAsync(Guid eventId, Guid settlementId, MarkSettlementPaidRequest request, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        var s = await db.Settlements.FirstOrDefaultAsync(x => x.Id == settlementId && x.EventId == eventId, ct)
                ?? throw new NotFoundException("Settlement", settlementId);
        Concurrency.EnsureVersion(s, request.RowVersion);
        if (!ctx.IsOrganizer && ctx.MemberId != s.FromMemberId && ctx.MemberId != s.ToMemberId)
            throw new ForbiddenException("Only the payer, the receiver or an organizer can confirm this payment.");

        s.MarkSettled(request.SettledDate ?? Today(), request.PaymentMethod, request.PaymentReference?.Trim());
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, s.Id, ct);
    }

    public async Task DeleteAsync(Guid eventId, Guid settlementId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();

        var s = await db.Settlements.FirstOrDefaultAsync(x => x.Id == settlementId && x.EventId == eventId, ct)
                ?? throw new NotFoundException("Settlement", settlementId);
        if (!ctx.IsOrganizer && (s.IsSettled || s.CreatedBy != currentUser.UserId))
            throw new ForbiddenException("Only organizers can remove a confirmed payment.");

        db.Settlements.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    private static IQueryable<Settlement> Query(IAppDbContext db) =>
        db.Settlements.AsNoTracking()
            .Include(s => s.FromMember).Include(s => s.ToMember).Include(s => s.Receipts)
            .IgnoreQueryFilters().Where(s => !s.IsDeleted);

    private static async Task<SettlementDto> GetExistingAsync(IAppDbContext db, Guid eventId, Guid id, CancellationToken ct)
    {
        var s = await Query(db).FirstOrDefaultAsync(x => x.Id == id && x.EventId == eventId, ct)
                ?? throw new ConflictException("A settlement with this id already exists in another event or was deleted.");
        return ToDto(s);
    }

    private static SettlementDto ToDto(Settlement s) => new(
        s.Id, s.EventId, s.FromMemberId, s.FromMember?.DisplayName ?? "?", s.ToMemberId, s.ToMember?.DisplayName ?? "?",
        s.Amount, s.IsSettled, s.SettledDate, s.PaymentMethod, s.PaymentReference, s.Notes, s.Receipts.ToDtos(),
        s.CreatedAt, s.RowVersion);
}
