using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Services;

namespace TripFundPro.Application.Common;

/// <summary>
/// A fully-loaded, read-only snapshot of one event's books plus computed balances and suggested transfers.
/// Shared by the dashboard, balance endpoint, settlement suggestions and reports, so every screen and every PDF
/// shows exactly the same numbers.
/// </summary>
public sealed class EventLedger
{
    public required Event Event { get; init; }
    public required IReadOnlyList<EventMember> Members { get; init; }
    public required IReadOnlyList<Advance> Advances { get; init; }
    public required IReadOnlyList<Expense> Expenses { get; init; }
    public required IReadOnlyList<Settlement> Settlements { get; init; }
    public required IReadOnlyList<MemberBalance> Balances { get; init; }
    public required IReadOnlyList<Transfer> SuggestedTransfers { get; init; }

    public decimal TotalSpent => Expenses.Sum(e => e.TotalAmount);
    public decimal TotalCollected => Advances.Sum(a => a.SignedAmount);

    public string NameOf(Guid memberId) => Members.FirstOrDefault(m => m.Id == memberId)?.DisplayName ?? "(removed)";

    public IReadOnlyList<BalanceDto> BalanceDtos() => Balances.Select(b => b.ToDto()).ToList();

    public IReadOnlyList<TransferDto> TransferDtos() =>
        SuggestedTransfers.Select(t => new TransferDto(t.FromMemberId, NameOf(t.FromMemberId), t.ToMemberId, NameOf(t.ToMemberId), t.Amount)).ToList();

    public static async Task<EventLedger> LoadAsync(IAppDbContext db, Event evt, CancellationToken ct)
    {
        // Members are loaded including soft-deleted rows so historic references always resolve.
        var members = await db.EventMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.EventId == evt.Id).ToListAsync(ct);

        var advances = await db.Advances.AsNoTracking()
            .Where(a => a.EventId == evt.Id).OrderBy(a => a.Date).ThenBy(a => a.CreatedAt).ToListAsync(ct);

        var expenses = await db.Expenses.AsNoTracking()
            .Include(e => e.Splits).Include(e => e.Items).Include(e => e.Category)
            .Where(e => e.EventId == evt.Id).OrderBy(e => e.ExpenseDate).ThenBy(e => e.CreatedAt)
            .AsSplitQuery().ToListAsync(ct);

        var settlements = await db.Settlements.AsNoTracking()
            .Where(s => s.EventId == evt.Id).OrderBy(s => s.CreatedAt).ToListAsync(ct);

        var balances = BalanceCalculator.Calculate(members, advances, expenses, settlements)
            // Hide soft-deleted members that never had a transaction.
            .Where(b => members.First(m => m.Id == b.MemberId) is { IsDeleted: false } || b.TotalPaid != 0 || b.TotalOwed != 0)
            .ToList();

        var transfers = SettlementOptimizer.Optimize(balances.Select(b => (b.MemberId, b.Net)));

        return new EventLedger
        {
            Event = evt,
            Members = members,
            Advances = advances,
            Expenses = expenses,
            Settlements = settlements,
            Balances = balances,
            SuggestedTransfers = transfers,
        };
    }
}
