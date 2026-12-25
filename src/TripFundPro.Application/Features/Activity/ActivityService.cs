using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Activity;

public interface IActivityService
{
    /// <summary>Newest-first, human-readable history of everything that changed in an event.</summary>
    Task<ActivityPageDto> ListAsync(Guid eventId, ActivityQuery query, CancellationToken ct = default);
}

/// <summary>
/// Activity feed built from <c>AuditLogs</c>, which the save interceptor writes in the same transaction as every change,
/// so the feed cannot miss or invent an edit. Every member can read it.
/// </summary>
internal sealed class ActivityService(IAppDbContextFactory dbFactory, EventAccess access) : IActivityService
{
    public const int MaxPageSize = 100;

    public async Task<ActivityPageDto> ListAsync(Guid eventId, ActivityQuery query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        int pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);

        var q = db.AuditLogs.AsNoTracking().Where(a => a.EventId == eventId);
        if (query.Before is { } before) q = q.Where(a => a.Id < before);

        // One extra row tells us whether there is an older page.
        var rows = await q.OrderByDescending(a => a.Id).Take(pageSize + 1)
            .Select(a => new ActivityEntry(a.Id, a.Timestamp, a.UserId, a.EntityName, a.EntityId, a.Action, a.Changes))
            .ToListAsync(ct);
        bool hasMore = rows.Count > pageSize;
        if (hasMore) rows.RemoveAt(rows.Count - 1);

        var lookups = await LoadLookupsAsync(db, eventId, ctx.Event.Currency, rows, ct);
        var items = rows.Select(r => ActivityFormatter.Format(r, lookups)).ToList();
        return new ActivityPageDto(items, hasMore ? rows[^1].Id : null);
    }

    private static async Task<ActivityLookups> LoadLookupsAsync(
        IAppDbContext db, Guid eventId, string currency, IReadOnlyList<ActivityEntry> rows, CancellationToken ct)
    {
        List<Guid> IdsOf(params string[] entityNames) => rows
            .Where(r => entityNames.Contains(r.EntityName))
            .Select(r => Guid.TryParse(r.EntityId, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty).Distinct().ToList();

        // Soft-deleted rows are included on purpose: the feed talks about things that were deleted.
        var members = await db.EventMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.EventId == eventId)
            .Select(m => new { m.Id, m.DisplayName, m.UserId, m.IsDeleted })
            .ToListAsync(ct);

        var receiptIds = IdsOf("ReceiptAttachment");
        var receipts = await db.Receipts.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.EventId == eventId && receiptIds.Contains(r.Id))
            .Select(r => new { r.Id, r.ExpenseId, r.AdvanceId, r.SettlementId })
            .ToListAsync(ct);

        var expenseIds = IdsOf("Expense").Concat(receipts.Where(r => r.ExpenseId != null).Select(r => r.ExpenseId!.Value)).Distinct().ToList();
        var advanceIds = IdsOf("Advance").Concat(receipts.Where(r => r.AdvanceId != null).Select(r => r.AdvanceId!.Value)).Distinct().ToList();
        var settlementIds = IdsOf("Settlement").Concat(receipts.Where(r => r.SettlementId != null).Select(r => r.SettlementId!.Value)).Distinct().ToList();
        var budgetIds = IdsOf("EventCategoryBudget");

        var expenses = await db.Expenses.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.EventId == eventId && expenseIds.Contains(e.Id))
            .Select(e => new { e.Id, e.Title, e.TotalAmount, e.CurrencyCode, e.OriginalAmount })
            .ToListAsync(ct);
        var advances = await db.Advances.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.EventId == eventId && advanceIds.Contains(a.Id))
            .Select(a => new { a.Id, a.MemberId, a.ReceivedByMemberId, a.Amount, a.Type })
            .ToListAsync(ct);
        var settlements = await db.Settlements.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.EventId == eventId && settlementIds.Contains(s.Id))
            .Select(s => new { s.Id, s.FromMemberId, s.ToMemberId, s.Amount })
            .ToListAsync(ct);
        var budgets = await db.CategoryBudgets.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.EventId == eventId && budgetIds.Contains(b.Id))
            .Select(b => new { b.Id, b.CategoryId })
            .ToListAsync(ct);
        var categories = await db.ExpenseCategories.IgnoreQueryFilters().AsNoTracking()
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(ct);

        return new ActivityLookups
        {
            Currency = currency,
            // If a user had several member rows (removed, then re-added), the live one wins.
            ActorNames = members.Where(m => m.UserId != null)
                .GroupBy(m => m.UserId!)
                .ToDictionary(g => g.Key, g => g.OrderBy(m => m.IsDeleted).First().DisplayName),
            MemberNames = members.ToDictionary(m => m.Id, m => m.DisplayName),
            CategoryNames = categories.ToDictionary(c => c.Id, c => c.Name),
            Expenses = expenses.ToDictionary(e => e.Id, e => new ActivityLookups.ExpenseInfo(e.Title, e.TotalAmount, e.CurrencyCode, e.OriginalAmount)),
            Advances = advances.ToDictionary(a => a.Id, a => new ActivityLookups.AdvanceInfo(a.MemberId, a.ReceivedByMemberId, a.Amount, a.Type == AdvanceType.Refund)),
            Settlements = settlements.ToDictionary(s => s.Id, s => new ActivityLookups.SettlementInfo(s.FromMemberId, s.ToMemberId, s.Amount)),
            BudgetCategories = budgets.ToDictionary(b => b.Id, b => b.CategoryId),
            Receipts = receipts.ToDictionary(r => r.Id, r => new ActivityLookups.ReceiptInfo(r.ExpenseId, r.AdvanceId, r.SettlementId)),
        };
    }
}
