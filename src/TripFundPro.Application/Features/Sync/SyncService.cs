using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Sync;

// ── Sync DTOs: flat rows that map 1:1 to the Flutter app's SQLite tables. Every row carries IsDeleted (tombstone)
//    and RowVersion (the server version the client must echo back when it updates the row).

public sealed record SyncEventDto(Guid Id, string Title, string? Description, DateOnly StartDate, DateOnly? EndDate,
    EventStatus Status, decimal? Budget, string Currency, bool IsDeleted, DateTimeOffset? UpdatedAt, ulong RowVersion);

public sealed record SyncMemberDto(Guid Id, Guid EventId, string? UserId, string DisplayName, string? Phone, string? Email,
    MemberRole Role, bool IsActive, bool IsDeleted, ulong RowVersion);

public sealed record SyncAdvanceDto(Guid Id, Guid EventId, Guid MemberId, Guid ReceivedByMemberId, AdvanceType Type, decimal Amount,
    PaymentMethod PaymentMethod, DateOnly Date, string? Reference, string? Notes, bool IsDeleted, ulong RowVersion);

public sealed record SyncSplitDto(Guid MemberId, decimal ShareAmount, decimal? Percentage, decimal? Units, string? Notes);

public sealed record SyncExpenseDto(Guid Id, Guid EventId, Guid PayerMemberId, Guid CategoryId, string Title, decimal TotalAmount,
    DateOnly ExpenseDate, string? Notes, SplitType SplitType, IReadOnlyList<SyncSplitDto> Splits, bool IsDeleted, ulong RowVersion);

public sealed record SyncSettlementDto(Guid Id, Guid EventId, Guid FromMemberId, Guid ToMemberId, decimal Amount, bool IsSettled,
    DateOnly? SettledDate, PaymentMethod? PaymentMethod, string? PaymentReference, string? Notes, bool IsDeleted, ulong RowVersion);

public sealed record SyncReceiptDto(Guid Id, Guid EventId, ReceiptTarget Target, Guid TargetId, string FileName, string ContentType,
    long SizeBytes, bool IsDeleted, ulong RowVersion);

public sealed record SyncCategoryDto(Guid Id, string Name, string Icon, string? Description, string Color, int SortOrder, bool IsDeleted);

/// <param name="NextToken">Opaque cursor. Store it and send it as <c>since</c> on the next pull.</param>
/// <param name="RevokedEventIds">Events the user lost access to; the client should purge them locally.</param>
public sealed record SyncPullResponse(
    string NextToken,
    DateTimeOffset ServerTime,
    IReadOnlyList<Guid> RevokedEventIds,
    IReadOnlyList<SyncEventDto> Events,
    IReadOnlyList<SyncMemberDto> Members,
    IReadOnlyList<SyncAdvanceDto> Advances,
    IReadOnlyList<SyncExpenseDto> Expenses,
    IReadOnlyList<SyncSettlementDto> Settlements,
    IReadOnlyList<SyncReceiptDto> Receipts,
    IReadOnlyList<SyncCategoryDto> Categories);

public interface ISyncService
{
    /// <summary>Returns every change visible to the caller since <paramref name="since"/> (null = full download).</summary>
    Task<SyncPullResponse> PullAsync(string? since, CancellationToken ct = default);
}

/// <summary>
/// Delta-sync "pull" for offline mobile clients, using SQL Server <c>rowversion</c> as the cursor.
/// </summary>
/// <remarks>
/// <para>Why rowversion instead of UpdatedAt timestamps: rowversion is database-wide, strictly increasing and immune
/// to clock skew. The page's upper bound is <c>MIN_ACTIVE_ROWVERSION()</c>, so rows written by transactions that are
/// still open (which may commit with a <i>lower</i> rowversion than rows already visible) are never skipped.</para>
/// <para>Push is done through the normal REST endpoints: the client replays its outbox with client-generated ids
/// (idempotent creates) and the last-known RowVersion (409 Conflict on stale updates).</para>
/// </remarks>
internal sealed class SyncService(IAppDbContextFactory dbFactory, ICurrentUser currentUser, TimeProvider clock) : ISyncService
{
    private const string TokenPrefix = "v1.";

    public async Task<SyncPullResponse> PullAsync(string? since, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenException("Authentication required.");
        ulong from = ParseToken(since);

        await using var db = await dbFactory.CreateAsync(ct);
        ulong upper = await db.GetMinActiveRowVersionAsync(ct); // exclusive

        var memberships = await db.EventMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.EventId, Active = m.IsActive && !m.IsDeleted, m.RowVersion })
            .ToListAsync(ct);

        var activeIds = memberships.Where(m => m.Active).Select(m => m.EventId).ToList();
        // Newly joined (or re-activated) events are downloaded in full: their older rows are below the client's cursor.
        var freshIds = memberships.Where(m => m.Active && m.RowVersion > from && m.RowVersion < upper).Select(m => m.EventId).ToList();
        var revoked = memberships.Where(m => !m.Active && m.RowVersion > from && m.RowVersion < upper).Select(m => m.EventId).ToList();

        var events = await db.Events.IgnoreQueryFilters().AsNoTracking()
            .Where(e => activeIds.Contains(e.Id) && e.RowVersion < upper &&
                        ((freshIds.Contains(e.Id) && !e.IsDeleted) || e.RowVersion > from))
            .Select(e => new SyncEventDto(e.Id, e.Title, e.Description, e.StartDate, e.EndDate, e.Status, e.Budget, e.Currency,
                e.IsDeleted, e.UpdatedAt ?? e.CreatedAt, e.RowVersion))
            .ToListAsync(ct);

        var members = await db.EventMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(x => activeIds.Contains(x.EventId) && x.RowVersion < upper &&
                        ((freshIds.Contains(x.EventId) && !x.IsDeleted) || x.RowVersion > from))
            .Select(x => new SyncMemberDto(x.Id, x.EventId, x.UserId, x.DisplayName, x.Phone, x.Email, x.Role, x.IsActive, x.IsDeleted, x.RowVersion))
            .ToListAsync(ct);

        var advances = await db.Advances.IgnoreQueryFilters().AsNoTracking()
            .Where(x => activeIds.Contains(x.EventId) && x.RowVersion < upper &&
                        ((freshIds.Contains(x.EventId) && !x.IsDeleted) || x.RowVersion > from))
            .Select(x => new SyncAdvanceDto(x.Id, x.EventId, x.MemberId, x.ReceivedByMemberId, x.Type, x.Amount, x.PaymentMethod,
                x.Date, x.Reference, x.Notes, x.IsDeleted, x.RowVersion))
            .ToListAsync(ct);

        var expenses = await db.Expenses.IgnoreQueryFilters().AsNoTracking()
            .Where(x => activeIds.Contains(x.EventId) && x.RowVersion < upper &&
                        ((freshIds.Contains(x.EventId) && !x.IsDeleted) || x.RowVersion > from))
            .Select(x => new SyncExpenseDto(x.Id, x.EventId, x.PayerMemberId, x.CategoryId, x.Title, x.TotalAmount, x.ExpenseDate,
                x.Notes, x.SplitType,
                x.Splits.Select(s => new SyncSplitDto(s.MemberId, s.ShareAmount, s.Percentage, s.Units, s.Notes)).ToList(),
                x.IsDeleted, x.RowVersion))
            .ToListAsync(ct);

        var settlements = await db.Settlements.IgnoreQueryFilters().AsNoTracking()
            .Where(x => activeIds.Contains(x.EventId) && x.RowVersion < upper &&
                        ((freshIds.Contains(x.EventId) && !x.IsDeleted) || x.RowVersion > from))
            .Select(x => new SyncSettlementDto(x.Id, x.EventId, x.FromMemberId, x.ToMemberId, x.Amount, x.IsSettled, x.SettledDate,
                x.PaymentMethod, x.PaymentReference, x.Notes, x.IsDeleted, x.RowVersion))
            .ToListAsync(ct);

        var receipts = await db.Receipts.IgnoreQueryFilters().AsNoTracking()
            .Where(x => activeIds.Contains(x.EventId) && x.RowVersion < upper &&
                        ((freshIds.Contains(x.EventId) && !x.IsDeleted) || x.RowVersion > from))
            .Select(x => new SyncReceiptDto(x.Id, x.EventId, x.Target,
                x.ExpenseId ?? x.AdvanceId ?? x.SettlementId ?? Guid.Empty,
                x.FileName, x.ContentType, x.SizeBytes, x.IsDeleted, x.RowVersion))
            .ToListAsync(ct);

        var categories = await db.ExpenseCategories.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.RowVersion > from && c.RowVersion < upper)
            .Select(c => new SyncCategoryDto(c.Id, c.Name, c.Icon, c.Description, c.Color, c.SortOrder, c.IsDeleted))
            .ToListAsync(ct);

        return new SyncPullResponse(
            TokenPrefix + (upper - 1).ToString(CultureInfo.InvariantCulture),
            clock.GetUtcNow(),
            revoked, events, members, advances, expenses, settlements, receipts, categories);
    }

    /// <summary>Unknown / malformed tokens fall back to a full download instead of failing.</summary>
    private static ulong ParseToken(string? token) =>
        token is not null && token.StartsWith(TokenPrefix, StringComparison.Ordinal) &&
        ulong.TryParse(token.AsSpan(TokenPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;
}
