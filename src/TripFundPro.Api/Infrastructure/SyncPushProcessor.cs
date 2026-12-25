using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using TripFundPro.Application.Features.Advances;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Members;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Application.Features.Sync;
using TripFundPro.Domain.Common;

namespace TripFundPro.Api.Infrastructure;

/// <summary>
/// Replays a batch of outbox operations through the same Application services as the REST endpoints, so rules,
/// authorization, idempotency and concurrency checks are identical. Each operation is its own unit of work.
/// </summary>
/// <remarks>
/// Order is kept: operations run one after another. A 4xx outcome (conflict or rejection) is reported and processing
/// continues, because later operations may not depend on it; a 5xx stops the batch so nothing is applied out of
/// order, and the rest come back as <see cref="SyncOperationStatus.Skipped"/>.
/// </remarks>
internal sealed class SyncPushProcessor(
    IServiceProvider services,
    IOptions<JsonOptions> jsonOptions,
    ILogger<SyncPushProcessor> logger)
{
    public const int MaxOperations = 200;

    private JsonSerializerOptions Json => jsonOptions.Value.SerializerOptions;

    public async Task<SyncPushResponse> ProcessAsync(SyncPushRequest request, CancellationToken ct)
    {
        var ops = request.Operations ?? [];
        if (ops.Count > MaxOperations)
            throw new DomainException($"Send at most {MaxOperations} operations per push; split the outbox into batches.");

        var results = new List<SyncOperationResult>(ops.Count);
        for (int i = 0; i < ops.Count; i++)
        {
            var op = ops[i];
            try
            {
                var data = await ApplyAsync(op, ct);
                results.Add(new SyncOperationResult(op.OpId, SyncOperationStatus.Applied, data is null ? 204 : 200, Data: data));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var problem = ProblemMapper.Map(ex);
                int status = problem.Status ?? 500;
                if (status >= 500)
                {
                    logger.LogError(ex, "Sync push operation {Type} failed", op.Type);
                    results.Add(new SyncOperationResult(op.OpId, SyncOperationStatus.Failed, status, problem.Title, problem.Detail));
                    results.AddRange(ops.Skip(i + 1).Select(o => new SyncOperationResult(o.OpId, SyncOperationStatus.Skipped, 0)));
                    return new SyncPushResponse(results, Completed: false);
                }

                var outcome = status == StatusCodes.Status409Conflict ? SyncOperationStatus.Conflict : SyncOperationStatus.Rejected;
                results.Add(new SyncOperationResult(op.OpId, outcome, status, problem.Title, problem.Detail));
            }
        }

        return new SyncPushResponse(results, Completed: true);
    }

    private async Task<object?> ApplyAsync(SyncOperation op, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(op.OpId)) throw new BadHttpRequestException("Every operation needs an opId.");

        switch (op.Type)
        {
            case SyncOperationTypes.EventCreate:
                return await Svc<IEventService>().CreateAsync(Body<CreateEventRequest>(op), ct);
            case SyncOperationTypes.EventUpdate:
                return await Svc<IEventService>().UpdateAsync(Event(op), Body<UpdateEventRequest>(op), ct);
            case SyncOperationTypes.EventStatus:
                return await Svc<IEventService>().ChangeStatusAsync(Event(op), Body<ChangeEventStatusRequest>(op), ct);
            case SyncOperationTypes.EventDelete:
                await Svc<IEventService>().DeleteAsync(Event(op), ct);
                return null;

            case SyncOperationTypes.MemberAdd:
                return await Svc<IMemberService>().AddAsync(Event(op), Body<AddMemberRequest>(op), ct);
            case SyncOperationTypes.MemberUpdate:
                return await Svc<IMemberService>().UpdateAsync(Event(op), Entity(op), Body<UpdateMemberRequest>(op), ct);
            case SyncOperationTypes.MemberRemove:
                return new { outcome = await Svc<IMemberService>().RemoveAsync(Event(op), Entity(op), ct) };

            case SyncOperationTypes.AdvanceCreate:
                return await Svc<IAdvanceService>().CreateAsync(Event(op), Body<SaveAdvanceRequest>(op), ct);
            case SyncOperationTypes.AdvanceUpdate:
                return await Svc<IAdvanceService>().UpdateAsync(Event(op), Entity(op), Body<SaveAdvanceRequest>(op), ct);
            case SyncOperationTypes.AdvanceDelete:
                await Svc<IAdvanceService>().DeleteAsync(Event(op), Entity(op), ct);
                return null;

            case SyncOperationTypes.ExpenseCreate:
                return await Svc<IExpenseService>().CreateAsync(Event(op), Body<SaveExpenseRequest>(op), ct);
            case SyncOperationTypes.ExpenseUpdate:
                return await Svc<IExpenseService>().UpdateAsync(Event(op), Entity(op), Body<SaveExpenseRequest>(op), ct);
            case SyncOperationTypes.ExpenseDelete:
                await Svc<IExpenseService>().DeleteAsync(Event(op), Entity(op), ct);
                return null;

            case SyncOperationTypes.SettlementRecord:
                return await Svc<ISettlementService>().RecordAsync(Event(op), Body<RecordSettlementRequest>(op), ct);
            case SyncOperationTypes.SettlementMarkPaid:
                return await Svc<ISettlementService>().MarkPaidAsync(Event(op), Entity(op), BodyOrDefault(op, new MarkSettlementPaidRequest()), ct);
            case SyncOperationTypes.SettlementConfirm:
                return await Svc<ISettlementService>().ConfirmAsync(Event(op), Entity(op), BodyOrDefault(op, new ConfirmSettlementRequest()), ct);
            case SyncOperationTypes.SettlementDispute:
                return await Svc<ISettlementService>().DisputeAsync(Event(op), Entity(op), Body<DisputeSettlementRequest>(op), ct);
            case SyncOperationTypes.SettlementRevoke:
                return await Svc<ISettlementService>().RevokeConfirmationAsync(Event(op), Entity(op), BodyOrDefault(op, new ConfirmSettlementRequest()), ct);
            case SyncOperationTypes.SettlementDelete:
                await Svc<ISettlementService>().DeleteAsync(Event(op), Entity(op), ct);
                return null;

            case SyncOperationTypes.BudgetSet:
                return await Svc<IBudgetService>().SetCategoryBudgetAsync(Event(op), Entity(op), Body<SetCategoryBudgetRequest>(op), ct);
            case SyncOperationTypes.BudgetRemove:
                return await Svc<IBudgetService>().RemoveCategoryBudgetAsync(Event(op), Entity(op), ct);

            case SyncOperationTypes.PaymentDetailSave:
                return await Svc<IPaymentDetailService>().SaveMineAsync(op.EntityId, Body<SavePaymentDetailRequest>(op), ct);
            case SyncOperationTypes.PaymentDetailDelete:
                await Svc<IPaymentDetailService>().DeleteMineAsync(Entity(op), ct);
                return null;

            default:
                throw new BadHttpRequestException($"Unknown operation type '{op.Type}'.");
        }
    }

    private T Svc<T>() where T : notnull => services.GetRequiredService<T>();

    private static Guid Event(SyncOperation op) =>
        op.EventId ?? throw new BadHttpRequestException($"Operation '{op.Type}' needs an eventId.");

    private static Guid Entity(SyncOperation op) =>
        op.EntityId ?? throw new BadHttpRequestException($"Operation '{op.Type}' needs an entityId.");

    private T Body<T>(SyncOperation op) where T : class =>
        op.Payload is { ValueKind: JsonValueKind.Object } p
            ? p.Deserialize<T>(Json) ?? throw new BadHttpRequestException($"Operation '{op.Type}' has an empty payload.")
            : throw new BadHttpRequestException($"Operation '{op.Type}' needs a JSON object payload.");

    private T BodyOrDefault<T>(SyncOperation op, T fallback) where T : class =>
        op.Payload is { ValueKind: JsonValueKind.Object } ? Body<T>(op) : fallback;
}
