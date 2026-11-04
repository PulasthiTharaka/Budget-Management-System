using TripFundPro.Domain.Common;

namespace TripFundPro.Domain.Services;

/// <summary>A suggested payment: <see cref="FromMemberId"/> pays <see cref="Amount"/> to <see cref="ToMemberId"/>.</summary>
public sealed record Transfer(Guid FromMemberId, Guid ToMemberId, decimal Amount);

/// <summary>
/// Debt simplification ("who pays whom") using a greedy minimum-cash-flow algorithm.
/// </summary>
/// <remarks>
/// <para>
/// Finding the absolute minimum number of transfers is NP-hard (it reduces to partitioning the balances into the
/// largest number of zero-sum groups). The greedy approach below is the industry standard (Splitwise-style): it is
/// O(n log n), deterministic, and never needs more than <c>n − 1</c> transfers for <c>n</c> non-zero members.
/// </para>
/// <para>
/// Steps:
/// <list type="number">
/// <item>Convert nets to cents and drop members who are already square.</item>
/// <item><b>Exact-match pass</b>: a debtor who owes exactly what a creditor is owed pays them directly. This removes
/// pairs in one transfer and is the most common way greedy alone would be sub-optimal.</item>
/// <item><b>Greedy pass</b>: repeatedly match the largest debtor with the largest creditor, transfer
/// <c>min(debt, credit)</c>, and push whoever still has a balance back into the heap.</item>
/// </list>
/// Ties are broken by member id so the same ledger always produces the same suggestions.
/// </para>
/// </remarks>
public static class SettlementOptimizer
{
    public static IReadOnlyList<Transfer> Optimize(IEnumerable<(Guid MemberId, decimal Net)> balances)
    {
        var nets = balances
            .Select(b => (b.MemberId, Minor: Money.ToMinor(b.Net)))
            .Where(b => b.Minor != 0)
            .OrderBy(b => b.MemberId)
            .ToList();

        if (nets.Sum(n => n.Minor) != 0)
            throw new DomainException("Ledger is unbalanced: member balances do not sum to zero.");

        var transfers = new List<Transfer>();

        // ── 1. Exact-match pass ────────────────────────────────────────────────────────────────
        var creditorsByAmount = nets
            .Where(n => n.Minor > 0)
            .GroupBy(n => n.Minor)
            .ToDictionary(g => g.Key, g => new Queue<Guid>(g.Select(x => x.MemberId)));

        var debtors = new List<(Guid MemberId, long Minor)>();
        var matchedCreditors = new HashSet<Guid>();
        foreach (var (memberId, minor) in nets.Where(n => n.Minor < 0))
        {
            if (creditorsByAmount.TryGetValue(-minor, out var queue) && queue.Count > 0)
            {
                var creditor = queue.Dequeue();
                matchedCreditors.Add(creditor);
                transfers.Add(new Transfer(memberId, creditor, Money.FromMinor(-minor)));
            }
            else
            {
                debtors.Add((memberId, -minor));
            }
        }

        // ── 2. Greedy pass on what is left (max-heaps keyed by amount, then id) ─────────────────
        var comparer = Comparer<(long Amount, Guid Id)>.Create((a, b) =>
        {
            int byAmount = b.Amount.CompareTo(a.Amount);      // larger amount first
            return byAmount != 0 ? byAmount : a.Id.CompareTo(b.Id);
        });

        var debtorHeap = new PriorityQueue<Guid, (long, Guid)>(comparer);
        foreach (var d in debtors) debtorHeap.Enqueue(d.MemberId, (d.Minor, d.MemberId));

        var creditorHeap = new PriorityQueue<Guid, (long, Guid)>(comparer);
        foreach (var c in nets.Where(n => n.Minor > 0 && !matchedCreditors.Contains(n.MemberId)))
            creditorHeap.Enqueue(c.MemberId, (c.Minor, c.MemberId));

        while (debtorHeap.TryDequeue(out var debtor, out var dKey) &&
               creditorHeap.TryDequeue(out var creditor, out var cKey))
        {
            long amount = Math.Min(dKey.Item1, cKey.Item1);
            transfers.Add(new Transfer(debtor, creditor, Money.FromMinor(amount)));

            if (dKey.Item1 > amount) debtorHeap.Enqueue(debtor, (dKey.Item1 - amount, debtor));
            if (cKey.Item1 > amount) creditorHeap.Enqueue(creditor, (cKey.Item1 - amount, creditor));
        }

        return transfers;
    }
}
