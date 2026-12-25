using TripFundPro.Domain.Entities;

namespace TripFundPro.Domain.Services;

/// <summary>
/// One member's position in the event ledger.
/// </summary>
/// <remarks>
/// <code>
/// Net = (AdvancesPaid + ExpensesPaid + SettlementsPaid)      ← money the member put in
///     − (FundsHeld    + ExpenseShare + SettlementsReceived)  ← money the member took out / consumed
/// </code>
/// Net &gt; 0 → the member should get money back. Net &lt; 0 → the member owes the group.
/// Across all members the nets always sum to exactly zero.
/// </remarks>
public sealed record MemberBalance(
    Guid MemberId,
    string DisplayName,
    bool IsActive,
    decimal AdvancesPaid,
    decimal FundsHeld,
    decimal ExpensesPaid,
    decimal ExpenseShare,
    decimal SettlementsPaid,
    decimal SettlementsReceived)
{
    /// <summary>Everything the member contributed.</summary>
    public decimal TotalPaid => AdvancesPaid + ExpensesPaid + SettlementsPaid;

    /// <summary>Everything the member is accountable for.</summary>
    public decimal TotalOwed => FundsHeld + ExpenseShare + SettlementsReceived;

    public decimal Net => TotalPaid - TotalOwed;

    /// <summary>
    /// Money the member actually put into the trip: everything paid, minus pool cash they still hold and settlements
    /// they received. Compared with <see cref="ExpenseShare"/> (what they consumed) it explains the net:
    /// <c>Net = NetContribution − ExpenseShare</c>.
    /// </summary>
    public decimal NetContribution => TotalPaid - FundsHeld - SettlementsReceived;
}

public static class BalanceCalculator
{
    /// <summary>Computes the balance of every member (active or not) from the raw ledger rows.</summary>
    /// <param name="expenses">Expenses with their <see cref="Expense.Splits"/> loaded.</param>
    public static IReadOnlyList<MemberBalance> Calculate(
        IEnumerable<EventMember> members,
        IEnumerable<Advance> advances,
        IEnumerable<Expense> expenses,
        IEnumerable<Settlement> settlements)
    {
        var acc = members.ToDictionary(m => m.Id, m => new Accumulator(m));

        foreach (var a in advances)
        {
            Get(acc, a.MemberId).AdvancesPaid += a.SignedAmount;
            Get(acc, a.ReceivedByMemberId).FundsHeld += a.SignedAmount;
        }

        foreach (var e in expenses)
        {
            Get(acc, e.PayerMemberId).ExpensesPaid += e.TotalAmount;
            foreach (var s in e.Splits)
                Get(acc, s.MemberId).ExpenseShare += s.ShareAmount;
        }

        foreach (var s in settlements.Where(s => s.IsSettled))
        {
            Get(acc, s.FromMemberId).SettlementsPaid += s.Amount;
            Get(acc, s.ToMemberId).SettlementsReceived += s.Amount;
        }

        return acc.Values
            .Select(a => new MemberBalance(a.Member.Id, a.Member.DisplayName, a.Member.IsActive,
                a.AdvancesPaid, a.FundsHeld, a.ExpensesPaid, a.ExpenseShare, a.SettlementsPaid, a.SettlementsReceived))
            .OrderBy(b => b.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Accumulator Get(Dictionary<Guid, Accumulator> acc, Guid memberId) =>
        acc.TryGetValue(memberId, out var a)
            ? a
            : throw new InvalidOperationException($"Ledger references member {memberId} that is not part of the event.");

    private sealed class Accumulator(EventMember member)
    {
        public EventMember Member { get; } = member;
        public decimal AdvancesPaid;
        public decimal FundsHeld;
        public decimal ExpensesPaid;
        public decimal ExpenseShare;
        public decimal SettlementsPaid;
        public decimal SettlementsReceived;
    }
}
