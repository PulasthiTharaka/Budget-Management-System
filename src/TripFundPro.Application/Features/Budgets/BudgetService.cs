using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Services;

namespace TripFundPro.Application.Features.Budgets;

public interface IBudgetService
{
    /// <summary>Overall and per-category spending against caps, with traffic-light health.</summary>
    Task<BudgetOverviewDto> GetOverviewAsync(Guid eventId, CancellationToken ct = default);

    /// <summary>Organizer: creates or changes the cap for one category.</summary>
    Task<BudgetOverviewDto> SetCategoryBudgetAsync(Guid eventId, Guid categoryId, SetCategoryBudgetRequest request, CancellationToken ct = default);

    /// <summary>Organizer: removes the cap for one category.</summary>
    Task<BudgetOverviewDto> RemoveCategoryBudgetAsync(Guid eventId, Guid categoryId, CancellationToken ct = default);

    /// <summary>Burn rate, daily trend, budgets and contribution vs consumption per member.</summary>
    Task<EventAnalyticsDto> GetAnalyticsAsync(Guid eventId, CancellationToken ct = default);
}

internal sealed class BudgetService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    TimeProvider clock,
    IValidator<SetCategoryBudgetRequest> validator) : IBudgetService
{
    public async Task<BudgetOverviewDto> GetOverviewAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);
        return await BuildOverviewAsync(db, ledger, ct);
    }

    public async Task<BudgetOverviewDto> SetCategoryBudgetAsync(
        Guid eventId, Guid categoryId, SetCategoryBudgetRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        EnsureEditable(ctx.Event);

        if (!await db.ExpenseCategories.AnyAsync(c => c.Id == categoryId, ct))
            throw new NotFoundException("Category", categoryId);

        var budget = await db.CategoryBudgets.FirstOrDefaultAsync(b => b.EventId == eventId && b.CategoryId == categoryId, ct);
        if (budget is null)
        {
            // Idempotent replay of an offline create: the same id must not be reused for something else.
            if (request.Id is { } clientId && await db.CategoryBudgets.IgnoreQueryFilters()
                    .AnyAsync(b => b.Id == clientId && (b.EventId != eventId || b.CategoryId != categoryId || b.IsDeleted), ct))
                throw new ConflictException("A category budget with this id already exists or was deleted.");

            budget = new EventCategoryBudget { Id = request.Id ?? Guid.CreateVersion7(), EventId = eventId, CategoryId = categoryId };
            db.CategoryBudgets.Add(budget);
        }
        else
        {
            Concurrency.EnsureVersion(budget, request.RowVersion);
        }

        budget.SetAmount(request.Amount);
        await db.SaveChangesAsync(ct);

        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);
        return await BuildOverviewAsync(db, ledger, ct);
    }

    public async Task<BudgetOverviewDto> RemoveCategoryBudgetAsync(Guid eventId, Guid categoryId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        EnsureEditable(ctx.Event);

        var budget = await db.CategoryBudgets.FirstOrDefaultAsync(b => b.EventId == eventId && b.CategoryId == categoryId, ct)
                     ?? throw new NotFoundException("Category budget", categoryId);
        db.CategoryBudgets.Remove(budget);
        await db.SaveChangesAsync(ct);

        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);
        return await BuildOverviewAsync(db, ledger, ct);
    }

    public async Task<EventAnalyticsDto> GetAnalyticsAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);
        return await BuildAnalyticsAsync(db, ledger, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), ct);
    }

    /// <summary>Builds the analytics for a loaded ledger. Shared with the executive reports.</summary>
    internal static async Task<EventAnalyticsDto> BuildAnalyticsAsync(IAppDbContext db, EventLedger ledger, DateOnly today, CancellationToken ct)
    {
        var evt = ledger.Event;

        var spending = ledger.Expenses.Select(e => (e.ExpenseDate, e.TotalAmount)).ToList();
        var burn = BudgetAnalyzer.CalculateBurnRate(evt.Budget, spending, evt.StartDate, evt.EndDate, today);

        // Trend: from the first expense (or the start) to the end date, or to today while the event is running.
        var from = spending.Count > 0 ? new[] { evt.StartDate, spending.Min(s => s.ExpenseDate) }.Min() : evt.StartDate;
        var lastSpend = spending.Count > 0 ? spending.Max(s => s.ExpenseDate) : from;
        var to = new[] { evt.EndDate ?? today, lastSpend }.Max();
        if (to.DayNumber - from.DayNumber > 366) from = to.AddDays(-366); // keep the chart readable
        var series = BudgetAnalyzer.DailySeries(spending, from, to)
            .Select(d => new DailySpendDto(d.Date, d.Amount, d.Cumulative)).ToList();

        var members = ledger.Balances
            .Select(b => new MemberFlowDto(b.MemberId, b.DisplayName, b.IsActive, b.NetContribution, b.ExpenseShare, b.Net))
            .OrderByDescending(m => m.Consumed).ToList();

        var foreign = ledger.Expenses
            .Where(e => e.IsForeignCurrency(evt.Currency))
            .GroupBy(e => e.CurrencyCode)
            .Select(g => new CurrencyTotalDto(g.Key, g.Sum(e => e.OriginalAmount), g.Sum(e => e.TotalAmount), g.Count()))
            .OrderByDescending(c => c.BaseTotal).ToList();

        return new EventAnalyticsDto(
            evt.Id, evt.Currency, today,
            new BurnRateDto(burn.ElapsedDays, burn.Spent, burn.DailyAverage, burn.Budget, burn.Remaining, burn.DaysOfRunway,
                burn.RunsOutOn, burn.DaysLeftInEvent, burn.ProjectedTotal, burn.OnTrack),
            series,
            await BuildOverviewAsync(db, ledger, ct),
            members,
            foreign);
    }

    /// <summary>Joins spending per category with the caps. Shared with reports and the public view.</summary>
    internal static async Task<BudgetOverviewDto> BuildOverviewAsync(IAppDbContext db, EventLedger ledger, CancellationToken ct)
    {
        var evt = ledger.Event;
        var caps = await db.CategoryBudgets.AsNoTracking().Include(b => b.Category)
            .Where(b => b.EventId == evt.Id).ToListAsync(ct);

        var spentByCategory = ledger.Expenses
            .GroupBy(e => e.CategoryId)
            .ToDictionary(g => g.Key, g => (Spent: g.Sum(e => e.TotalAmount), Count: g.Count(), Category: g.First().Category!));

        var categoryIds = spentByCategory.Keys.Union(caps.Select(c => c.CategoryId));
        var rows = categoryIds.Select(id =>
            {
                var cap = caps.FirstOrDefault(c => c.CategoryId == id);
                var (spent, count, category) = spentByCategory.TryGetValue(id, out var s)
                    ? s
                    : (0m, 0, cap!.Category ?? new ExpenseCategory { Id = id, Name = "(removed category)" });
                return new CategoryBudgetDto(
                    id, category.Name, category.Icon, category.Color, spent, count,
                    cap?.Amount,
                    cap is null ? null : cap.Amount - spent,
                    cap is null ? null : BudgetAnalyzer.PercentUsed(spent, cap.Amount),
                    cap is null ? null : BudgetAnalyzer.Classify(spent, cap.Amount),
                    cap?.Id,
                    cap?.RowVersion);
            })
            // Capped categories first (most used first), then uncapped ones by spend.
            .OrderBy(r => r.Cap is null).ThenByDescending(r => r.PercentUsed ?? 0).ThenByDescending(r => r.Spent)
            .ToList();

        var total = ledger.TotalSpent;
        return new BudgetOverviewDto(
            evt.Id, evt.Currency, evt.Budget, total,
            evt.Budget is { } b ? BudgetAnalyzer.PercentUsed(total, b) : null,
            evt.Budget is { } b2 ? BudgetAnalyzer.Classify(total, b2) : null,
            caps.Sum(c => c.Amount),
            rows);
    }

    private static void EnsureEditable(Event evt)
    {
        if (evt.IsLocked) throw new DomainException("Closed or cancelled events cannot be edited.");
    }
}
