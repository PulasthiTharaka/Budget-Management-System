using System.Text.Json;

namespace TripFundPro.Application.Features.Sync;

/// <summary>Operation names accepted by <c>POST /api/sync/push</c>. Payloads are the same JSON bodies as the REST endpoints.</summary>
public static class SyncOperationTypes
{
    public const string EventCreate = "event.create";
    public const string EventUpdate = "event.update";
    public const string EventStatus = "event.status";
    public const string EventDelete = "event.delete";
    public const string MemberAdd = "member.add";
    public const string MemberUpdate = "member.update";
    public const string MemberRemove = "member.remove";
    public const string AdvanceCreate = "advance.create";
    public const string AdvanceUpdate = "advance.update";
    public const string AdvanceDelete = "advance.delete";
    public const string ExpenseCreate = "expense.create";
    public const string ExpenseUpdate = "expense.update";
    public const string ExpenseDelete = "expense.delete";
    public const string SettlementRecord = "settlement.record";
    public const string SettlementMarkPaid = "settlement.markPaid";
    public const string SettlementConfirm = "settlement.confirm";
    public const string SettlementDispute = "settlement.dispute";
    public const string SettlementRevoke = "settlement.revoke";
    public const string SettlementDelete = "settlement.delete";
    public const string BudgetSet = "budget.set";
    public const string BudgetRemove = "budget.remove";
    public const string PaymentDetailSave = "paymentDetail.save";
    public const string PaymentDetailDelete = "paymentDetail.delete";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        EventCreate, EventUpdate, EventStatus, EventDelete, MemberAdd, MemberUpdate, MemberRemove,
        AdvanceCreate, AdvanceUpdate, AdvanceDelete, ExpenseCreate, ExpenseUpdate, ExpenseDelete,
        SettlementRecord, SettlementMarkPaid, SettlementConfirm, SettlementDispute, SettlementRevoke, SettlementDelete,
        BudgetSet, BudgetRemove, PaymentDetailSave, PaymentDetailDelete,
    };
}

/// <param name="OpId">The client's outbox key (e.g. its <c>seq</c>), echoed in the result.</param>
/// <param name="Type">One of <see cref="SyncOperationTypes"/>.</param>
/// <param name="EventId">The event the operation belongs to (not needed for <c>event.create</c> and <c>paymentDetail.*</c>).</param>
/// <param name="EntityId">
/// The row being changed: the expense, advance, member, settlement or payment detail id; the category id for
/// <c>budget.*</c>. Not needed for creates (the id travels in the payload).
/// </param>
/// <param name="Payload">The request body the matching REST endpoint takes. Omit for deletes.</param>
public sealed record SyncOperation(string OpId, string Type, Guid? EventId = null, Guid? EntityId = null, JsonElement? Payload = null);

public sealed record SyncPushRequest(IReadOnlyList<SyncOperation> Operations);

/// <summary>Outcome of one operation.</summary>
public static class SyncOperationStatus
{
    /// <summary>Done (or already done: creates are idempotent). <c>data</c> holds the fresh row with its new rowVersion.</summary>
    public const string Applied = "applied";
    /// <summary>409: the row changed on the server. Show "yours vs server".</summary>
    public const string Conflict = "conflict";
    /// <summary>400, 403, 404 or 422: the server will never accept this as sent. Show <c>detail</c> and drop or fix it.</summary>
    public const string Rejected = "rejected";
    /// <summary>500: a server problem. Processing stopped here; retry this and the following operations later.</summary>
    public const string Failed = "failed";
    /// <summary>Not attempted because an earlier operation failed. Keep it in the outbox.</summary>
    public const string Skipped = "skipped";
}

/// <param name="HttpStatus">The status the equivalent REST call would have returned.</param>
/// <param name="Data">For applied operations, the same response body the REST endpoint returns.</param>
public sealed record SyncOperationResult(
    string OpId,
    string Status,
    int HttpStatus,
    string? Title = null,
    string? Detail = null,
    object? Data = null);

/// <param name="Completed">False when a server error stopped processing; the remaining operations are <c>skipped</c>.</param>
public sealed record SyncPushResponse(IReadOnlyList<SyncOperationResult> Results, bool Completed);
