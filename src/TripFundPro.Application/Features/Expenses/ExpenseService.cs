using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Services;

namespace TripFundPro.Application.Features.Expenses;

public interface IExpenseService
{
    Task<PagedResult<ExpenseListItemDto>> ListAsync(Guid eventId, ExpenseQuery query, CancellationToken ct = default);
    Task<ExpenseDto> GetAsync(Guid eventId, Guid expenseId, CancellationToken ct = default);
    Task<ExpenseDto> CreateAsync(Guid eventId, SaveExpenseRequest request, CancellationToken ct = default);
    Task<ExpenseDto> UpdateAsync(Guid eventId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid eventId, Guid expenseId, CancellationToken ct = default);
}

/// <summary>
/// Expense log. Organizers can record any expense; participants can record and edit expenses they paid themselves.
/// </summary>
internal sealed class ExpenseService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    IValidator<SaveExpenseRequest> validator) : IExpenseService
{
    public async Task<PagedResult<ExpenseListItemDto>> ListAsync(Guid eventId, ExpenseQuery query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);

        var q = db.Expenses.AsNoTracking().Where(e => e.EventId == eventId);
        if (query.CategoryId is { } cat) q = q.Where(e => e.CategoryId == cat);
        if (query.PayerMemberId is { } payer) q = q.Where(e => e.PayerMemberId == payer);
        if (query.ParticipantMemberId is { } part) q = q.Where(e => e.Splits.Any(s => s.MemberId == part));
        if (query.From is { } from) q = q.Where(e => e.ExpenseDate >= from);
        if (query.To is { } to) q = q.Where(e => e.ExpenseDate <= to);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = q.Where(e => e.Title.Contains(term) || (e.Notes != null && e.Notes.Contains(term)));
        }

        int pageSize = Math.Clamp(query.PageSize, 1, 200);
        int page = Math.Max(query.Page, 1);
        int total = await q.CountAsync(ct);

        var items = await q
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new ExpenseListItemDto(
                e.Id, e.Title, e.CategoryId, e.Category!.Name, e.Category.Icon, e.Category.Color,
                e.PayerMemberId, e.PayerMember!.DisplayName, e.TotalAmount, e.ExpenseDate, e.SplitType,
                e.Splits.Count, e.Receipts.Count))
            .ToListAsync(ct);

        return new PagedResult<ExpenseListItemDto>(items, page, pageSize, total);
    }

    public async Task<ExpenseDto> GetAsync(Guid eventId, Guid expenseId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireMemberAsync(db, eventId, ct);
        return await LoadDtoAsync(db, eventId, expenseId, ct) ?? throw new NotFoundException("Expense", expenseId);
    }

    public async Task<ExpenseDto> CreateAsync(Guid eventId, SaveExpenseRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSpending();
        EnsureCanActAsPayer(ctx, request.PayerMemberId);

        if (request.Id is { } clientId && await db.Expenses.IgnoreQueryFilters().AnyAsync(e => e.Id == clientId, ct))
        {
            return await LoadDtoAsync(db, eventId, clientId, ct)
                   ?? throw new ConflictException("An expense with this id already exists in another event or was deleted.");
        }

        var expense = new Expense { Id = request.Id ?? Guid.CreateVersion7(), EventId = eventId, Title = request.Title };
        await ApplyAsync(db, expense, request, ct);
        db.Expenses.Add(expense);
        await db.SaveChangesAsync(ct);

        return (await LoadDtoAsync(db, eventId, expense.Id, ct))!;
    }

    public async Task<ExpenseDto> UpdateAsync(Guid eventId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSpending();

        var expense = await db.Expenses.Include(e => e.Splits)
                          .FirstOrDefaultAsync(e => e.Id == expenseId && e.EventId == eventId, ct)
                      ?? throw new NotFoundException("Expense", expenseId);
        Concurrency.EnsureVersion(expense, request.RowVersion);
        EnsureCanActAsPayer(ctx, expense.PayerMemberId);
        EnsureCanActAsPayer(ctx, request.PayerMemberId);

        // ApplySplits clears the collection, so EF deletes the old rows as orphans and inserts the new ones.
        // Touching UpdatedAt guarantees the expense row itself changes, which bumps its rowversion so sync
        // clients pick up split-only edits.
        await ApplyAsync(db, expense, request, ct);
        expense.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        return (await LoadDtoAsync(db, eventId, expense.Id, ct))!;
    }

    public async Task DeleteAsync(Guid eventId, Guid expenseId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        ctx.Event.EnsureAcceptsSpending();
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == expenseId && e.EventId == eventId, ct)
                      ?? throw new NotFoundException("Expense", expenseId);
        EnsureCanActAsPayer(ctx, expense.PayerMemberId);

        db.Expenses.Remove(expense); // soft delete; splits stay attached to the tombstone for audit
        await db.SaveChangesAsync(ct);
    }

    private static void EnsureCanActAsPayer(EventAccessContext ctx, Guid payerMemberId)
    {
        if (!ctx.IsOrganizer && ctx.MemberId != payerMemberId)
            throw new ForbiddenException("Participants can only record and edit expenses they paid themselves.");
    }

    private static async Task ApplyAsync(IAppDbContext db, Expense expense, SaveExpenseRequest r, CancellationToken ct)
    {
        var members = await db.EventMembers.AsNoTracking()
            .Where(m => m.EventId == expense.EventId)
            .Select(m => new { m.Id, m.IsActive })
            .ToListAsync(ct);
        var activeIds = members.Where(m => m.IsActive).Select(m => m.Id).ToHashSet();
        var currentSplitIds = expense.Splits.Select(s => s.MemberId).ToHashSet();

        if (!members.Any(m => m.Id == r.PayerMemberId))
            throw new DomainException("The payer is not a member of this event.");

        if (!await db.ExpenseCategories.AnyAsync(c => c.Id == r.CategoryId, ct))
            throw new DomainException("Unknown expense category.");

        var splits = r.Splits.Count > 0
            ? r.Splits
            : activeIds.Select(id => new SplitRequest(id)).ToList();

        // Inactive members may stay on an expense they were already part of, but cannot be newly added.
        var invalid = splits.Where(s => !activeIds.Contains(s.MemberId) && !currentSplitIds.Contains(s.MemberId)).ToList();
        if (invalid.Count > 0) throw new DomainException("Some selected participants are not active members of this event.");

        expense.Title = r.Title.Trim();
        expense.PayerMemberId = r.PayerMemberId;
        expense.CategoryId = r.CategoryId;
        expense.TotalAmount = r.TotalAmount;
        expense.ExpenseDate = r.ExpenseDate;
        expense.Notes = r.Notes?.Trim();
        expense.ApplySplits(r.SplitType,
            splits.Select(s => new SplitInput(s.MemberId, s.Amount, s.Percentage, s.Units, s.Notes)).ToList());
    }

    private static async Task<ExpenseDto?> LoadDtoAsync(IAppDbContext db, Guid eventId, Guid expenseId, CancellationToken ct)
    {
        var e = await db.Expenses.AsNoTracking()
            .Include(x => x.Category)
            .Include(x => x.Splits)
            .Include(x => x.Receipts)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == expenseId && x.EventId == eventId, ct);
        if (e is null) return null;

        var names = await db.EventMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.EventId == eventId)
            .ToDictionaryAsync(m => m.Id, m => m.DisplayName, ct);
        string Name(Guid id) => names.GetValueOrDefault(id, "(removed)");

        return new ExpenseDto(
            e.Id, e.EventId, e.Title, e.CategoryId, e.Category!.Name, e.Category.Icon,
            e.PayerMemberId, Name(e.PayerMemberId), e.TotalAmount, e.ExpenseDate, e.Notes, e.SplitType,
            e.Splits.OrderBy(s => Name(s.MemberId))
                .Select(s => new ExpenseSplitDto(s.MemberId, Name(s.MemberId), s.ShareAmount, s.Percentage, s.Units, s.Notes))
                .ToList(),
            e.Receipts.ToDtos(), e.CreatedAt, e.CreatedBy, e.RowVersion);
    }
}
