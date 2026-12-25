namespace TripFundPro.Application.Features.Activity;

/// <summary>One field that changed, already formatted for display ("LKR 12,000.00", "Nimal", "13 Dec 2026").</summary>
public sealed record ActivityChangeDto(string Field, string? From, string? To);

/// <param name="Action">Created, Updated or Deleted.</param>
/// <param name="EntityType">Expense, Advance, Settlement, Member, Event, Receipt, Budget or ShareLink.</param>
/// <param name="Icon">Bootstrap Icons name for the feed.</param>
/// <param name="Summary">A sentence such as "Pulasthi updated 'Dinner at Ella' from LKR 12,000.00 to LKR 14,500.00".</param>
public sealed record ActivityItemDto(
    long Id,
    DateTimeOffset Timestamp,
    string Actor,
    string Action,
    string EntityType,
    string EntityId,
    string Icon,
    string Summary,
    IReadOnlyList<ActivityChangeDto> Changes);

/// <param name="NextBefore">Pass as <c>before</c> to load older entries; null when there are none.</param>
public sealed record ActivityPageDto(IReadOnlyList<ActivityItemDto> Items, long? NextBefore);

/// <param name="Before">Only entries older than this id (from <see cref="ActivityPageDto.NextBefore"/>).</param>
public sealed record ActivityQuery(long? Before = null, int PageSize = 30);

/// <summary>A raw audit row, as the formatter needs it.</summary>
public sealed record ActivityEntry(long Id, DateTimeOffset Timestamp, string? UserId, string EntityName, string EntityId, string Action, string? ChangesJson);

/// <summary>Names the formatter needs to turn ids into words.</summary>
public sealed class ActivityLookups
{
    public required string Currency { get; init; }
    public IReadOnlyDictionary<string, string> ActorNames { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<Guid, string> MemberNames { get; init; } = new Dictionary<Guid, string>();
    public IReadOnlyDictionary<Guid, string> CategoryNames { get; init; } = new Dictionary<Guid, string>();
    public IReadOnlyDictionary<Guid, ExpenseInfo> Expenses { get; init; } = new Dictionary<Guid, ExpenseInfo>();
    public IReadOnlyDictionary<Guid, AdvanceInfo> Advances { get; init; } = new Dictionary<Guid, AdvanceInfo>();
    public IReadOnlyDictionary<Guid, SettlementInfo> Settlements { get; init; } = new Dictionary<Guid, SettlementInfo>();
    public IReadOnlyDictionary<Guid, Guid> BudgetCategories { get; init; } = new Dictionary<Guid, Guid>();
    public IReadOnlyDictionary<Guid, ReceiptInfo> Receipts { get; init; } = new Dictionary<Guid, ReceiptInfo>();

    public sealed record ExpenseInfo(string Title, decimal TotalAmount, string CurrencyCode, decimal OriginalAmount);
    public sealed record AdvanceInfo(Guid MemberId, Guid ReceivedByMemberId, decimal Amount, bool IsRefund);
    public sealed record SettlementInfo(Guid FromMemberId, Guid ToMemberId, decimal Amount);
    public sealed record ReceiptInfo(Guid? ExpenseId, Guid? AdvanceId, Guid? SettlementId);
}
