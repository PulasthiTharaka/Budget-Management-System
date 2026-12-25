using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Settlements;

public interface ISettlementService
{
    /// <summary>Per-member balances plus the minimal set of transfers that squares everyone.</summary>
    Task<BalanceSheetDto> GetBalanceSheetAsync(Guid eventId, CancellationToken ct = default);
    Task<IReadOnlyList<SettlementDto>> ListAsync(Guid eventId, CancellationToken ct = default);
    Task<SettlementDto> RecordAsync(Guid eventId, RecordSettlementRequest request, CancellationToken ct = default);
    /// <summary>
    /// The payer records that the money was sent. When the recipient or an organizer calls it, the payment is
    /// confirmed at once (kept for clients that only know this action).
    /// </summary>
    Task<SettlementDto> MarkPaidAsync(Guid eventId, Guid settlementId, MarkSettlementPaidRequest request, CancellationToken ct = default);

    /// <summary>The recipient (or an organizer) confirms the money arrived. Only then does it change balances.</summary>
    Task<SettlementDto> ConfirmAsync(Guid eventId, Guid settlementId, ConfirmSettlementRequest request, CancellationToken ct = default);

    /// <summary>The recipient (or an organizer) says a payment marked as paid did not arrive.</summary>
    Task<SettlementDto> DisputeAsync(Guid eventId, Guid settlementId, DisputeSettlementRequest request, CancellationToken ct = default);

    /// <summary>Organizer correction: un-confirm a payment so it stops counting.</summary>
    Task<SettlementDto> RevokeConfirmationAsync(Guid eventId, Guid settlementId, ConfirmSettlementRequest request, CancellationToken ct = default);

    /// <summary>"Who pays whom" cards with the recipients' payment details and payments in flight.</summary>
    Task<SettleUpDto> GetSettleUpAsync(Guid eventId, CancellationToken ct = default);
    Task DeleteAsync(Guid eventId, Guid settlementId, CancellationToken ct = default);
}

internal sealed class SettlementService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    ICurrentUser currentUser,
    TimeProvider clock,
    IValidator<RecordSettlementRequest> validator,
    IValidator<DisputeSettlementRequest> disputeValidator) : ISettlementService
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
            .OrderBy(s => s.Status == SettlementStatus.Confirmed).ThenByDescending(s => s.CreatedAt).ToListAsync(ct);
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
            PaymentMethod = request.PaymentMethod,
            PaymentReference = request.PaymentReference?.Trim(),
            Notes = request.Notes?.Trim(),
        };
        if (request.IsSettled)
        {
            settlement.MarkPaid(request.SettledDate ?? Today(), request.PaymentMethod, settlement.PaymentReference);
            if (CanConfirm(ctx, settlement)) settlement.Confirm(Today(), currentUser.UserId, clock.GetUtcNow());
        }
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

        // The recipient or an organizer confirms receipt straight away; the payer's "paid" waits for confirmation.
        if (CanConfirm(ctx, s))
        {
            if (request.SettledDate is { } date) s.SettledDate = date;
            s.PaymentMethod = request.PaymentMethod ?? s.PaymentMethod;
            s.PaymentReference = request.PaymentReference?.Trim() ?? s.PaymentReference;
            s.Confirm(Today(), currentUser.UserId, clock.GetUtcNow());
        }
        else
        {
            s.MarkPaid(request.SettledDate ?? Today(), request.PaymentMethod, request.PaymentReference?.Trim());
        }
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, s.Id, ct);
    }

    public async Task<SettlementDto> ConfirmAsync(Guid eventId, Guid settlementId, ConfirmSettlementRequest request, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var (ctx, s) = await LoadForActionAsync(db, eventId, settlementId, request.RowVersion, ct);
        if (!CanConfirm(ctx, s)) throw new ForbiddenException("Only the recipient or an organizer can confirm this payment.");

        s.Confirm(Today(), currentUser.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, s.Id, ct);
    }

    public async Task<SettlementDto> DisputeAsync(Guid eventId, Guid settlementId, DisputeSettlementRequest request, CancellationToken ct = default)
    {
        await disputeValidator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var (ctx, s) = await LoadForActionAsync(db, eventId, settlementId, request.RowVersion, ct);
        if (!CanConfirm(ctx, s)) throw new ForbiddenException("Only the recipient or an organizer can dispute this payment.");

        s.Dispute(request.Reason);
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, s.Id, ct);
    }

    public async Task<SettlementDto> RevokeConfirmationAsync(Guid eventId, Guid settlementId, ConfirmSettlementRequest request, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var (ctx, s) = await LoadForActionAsync(db, eventId, settlementId, request.RowVersion, ct);
        if (!ctx.IsOrganizer) throw new ForbiddenException("Only organizers can un-confirm a payment.");

        s.RevokeConfirmation();
        await db.SaveChangesAsync(ct);
        return await GetExistingAsync(db, eventId, s.Id, ct);
    }

    public async Task<SettleUpDto> GetSettleUpAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);
        var me = ctx.MemberId;

        var open = (await Query(db).Where(s => s.EventId == eventId && s.Status != SettlementStatus.Confirmed)
                .OrderByDescending(s => s.CreatedAt).ToListAsync(ct))
            .Select(ToDto).ToList();

        var recipientIds = ledger.SuggestedTransfers.Select(t => t.ToMemberId).ToHashSet();
        var details = await PaymentDetailService.LoadForMembersAsync(
            db, ledger.Members.Where(m => recipientIds.Contains(m.Id)).ToList(), ct);

        var cards = ledger.SuggestedTransfers
            .Select(t => new SettleUpCardDto(
                t.FromMemberId, ledger.NameOf(t.FromMemberId), t.ToMemberId, ledger.NameOf(t.ToMemberId), t.Amount,
                me == t.FromMemberId, me == t.ToMemberId,
                details.GetValueOrDefault(t.ToMemberId, []),
                open.Where(s => s.FromMemberId == t.FromMemberId && s.ToMemberId == t.ToMemberId &&
                                s.Status is SettlementStatus.Paid or SettlementStatus.Pending).ToList()))
            // The caller's own cards first, then the largest amounts.
            .OrderByDescending(c => c.IPay || c.IReceive).ThenByDescending(c => c.Amount)
            .ToList();

        return new SettleUpDto(
            eventId,
            ctx.Event.Currency,
            me,
            me is { } id ? ledger.Balances.FirstOrDefault(b => b.MemberId == id)?.Net : null,
            cards,
            open.Where(s => s.Status == SettlementStatus.Paid && (s.ToMemberId == me || (ctx.IsOrganizer && !HasAccount(ledger, s.ToMemberId)))).ToList(),
            open.Where(s => s.Status == SettlementStatus.Disputed).ToList());
    }

    private static bool HasAccount(EventLedger ledger, Guid memberId) =>
        ledger.Members.FirstOrDefault(m => m.Id == memberId)?.UserId is not null;

    private async Task<(EventAccessContext Ctx, Settlement Settlement)> LoadForActionAsync(
        IAppDbContext db, Guid eventId, Guid settlementId, ulong? rowVersion, CancellationToken ct)
    {
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSettlements();
        var s = await db.Settlements.FirstOrDefaultAsync(x => x.Id == settlementId && x.EventId == eventId, ct)
                ?? throw new NotFoundException("Settlement", settlementId);
        Concurrency.EnsureVersion(s, rowVersion);
        return (ctx, s);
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

    /// <summary>The recipient confirms receipt; organizers can confirm for members without an account.</summary>
    private static bool CanConfirm(EventAccessContext ctx, Settlement s) => ctx.IsOrganizer || ctx.MemberId == s.ToMemberId;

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
        s.Amount, s.Status, s.SettledDate, s.PaymentMethod, s.PaymentReference, s.Notes, s.Receipts.ToDtos(),
        s.CreatedAt, s.RowVersion, s.ConfirmedAt, s.DisputeReason);
}
