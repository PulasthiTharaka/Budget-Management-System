using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TripFundPro.Application.Abstractions;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;

namespace TripFundPro.Infrastructure.Persistence;

/// <summary>
/// Cross-cutting persistence rules applied on every SaveChanges:
/// <list type="number">
/// <item>Stamps Created*/Updated* audit columns.</item>
/// <item>Turns deletes of <see cref="BaseEntity"/> into soft deletes (rows become sync tombstones).</item>
/// <item>Writes an <see cref="AuditLog"/> row with the changed properties (old → new) in the same transaction.</item>
/// </list>
/// </summary>
public sealed class AuditInterceptor(ICurrentUser currentUser, TimeProvider clock) : SaveChangesInterceptor
{
    private static readonly HashSet<string> IgnoredProperties =
        [nameof(BaseEntity.RowVersion), nameof(BaseEntity.UpdatedAt), nameof(BaseEntity.UpdatedBy), nameof(BaseEntity.CreatedAt), nameof(BaseEntity.CreatedBy),
         // Share-link view counters change on every public visit; they are telemetry, not edits.
         nameof(EventShareLink.LastAccessedAt), nameof(EventShareLink.AccessCount)];

    /// <summary>Recorded as changed, but never with their values: secrets and bank details stay out of the audit trail.</summary>
    private static readonly HashSet<string> MaskedProperties =
        [nameof(EventShareLink.TokenHash), nameof(PaymentDetail.AccountIdentifier), nameof(PaymentDetail.QrStorageKey)];

    private const string Masked = "(hidden)";

    /// <summary>Enums are written by name so the activity feed (and humans reading the table) see "Confirmed", not 2.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>
    /// Pseudo-property recorded on an expense whose split or item rows changed. Those child rows are not audited on
    /// their own, and without this an edit that only changes who shares a bill would leave no trace.
    /// </summary>
    public const string SplitChangedProperty = "Split";

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is not null) Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null) Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext context)
    {
        context.ChangeTracker.DetectChanges();
        var now = clock.GetUtcNow();
        var userId = currentUser.UserId;
        var logs = new List<AuditLog>();

        var expensesWithSplitChanges = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Deleted or EntityState.Modified)
            .Select(e => e.Entity switch
            {
                ExpenseSplit s => (Guid?)s.ExpenseId,
                ExpenseItem i => i.ExpenseId,
                _ => null,
            })
            .OfType<Guid>()
            .ToHashSet();

        foreach (var entry in context.ChangeTracker.Entries<BaseEntity>().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy ??= userId;
                    logs.Add(Log(entry, "Created", now, userId));
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = userId;
                    var log = Log(entry, "Updated", now, userId);
                    if (entry.Entity is Expense x && expensesWithSplitChanges.Contains(x.Id))
                        log.Changes = AddSplitChange(log.Changes);
                    logs.Add(log);
                    break;

                case EntityState.Deleted:
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.DeletedAt = now;
                    entry.Entity.DeletedBy = userId;
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = userId;
                    logs.Add(Log(entry, "Deleted", now, userId));
                    break;
            }
        }

        if (logs.Count > 0) context.Set<AuditLog>().AddRange(logs.Where(l => l.Action != "Updated" || l.Changes != "{}"));
    }

    private static AuditLog Log(EntityEntry<BaseEntity> entry, string action, DateTimeOffset now, string? userId)
    {
        var changes = new Dictionary<string, object?>();
        foreach (var p in entry.Properties)
        {
            if (IgnoredProperties.Contains(p.Metadata.Name)) continue;
            bool masked = MaskedProperties.Contains(p.Metadata.Name);
            if (action == "Created") changes[p.Metadata.Name] = masked ? Masked : p.CurrentValue;
            else if (action == "Updated" && p.IsModified && !Equals(p.OriginalValue, p.CurrentValue))
                changes[p.Metadata.Name] = masked ? new { old = Masked, @new = Masked } : new { old = p.OriginalValue, @new = p.CurrentValue };
        }

        return new AuditLog
        {
            EntityName = entry.Metadata.ClrType.Name,
            EntityId = entry.Entity.Id.ToString(),
            EventId = entry.Entity switch
            {
                Event e => e.Id,
                EventMember m => m.EventId,
                Advance a => a.EventId,
                Expense x => x.EventId,
                Settlement s => s.EventId,
                ReceiptAttachment r => r.EventId,
                EventCategoryBudget b => b.EventId,
                EventShareLink l => l.EventId,
                _ => null,
            },
            Action = action,
            Changes = action == "Deleted" ? null : JsonSerializer.Serialize(changes, JsonOptions),
            UserId = userId,
            Timestamp = now,
        };
    }

    private static string AddSplitChange(string? changesJson)
    {
        var changes = string.IsNullOrEmpty(changesJson)
            ? new Dictionary<string, object?>()
            : JsonSerializer.Deserialize<Dictionary<string, object?>>(changesJson) ?? [];
        changes[SplitChangedProperty] = new { old = (string?)null, @new = "changed" };
        return JsonSerializer.Serialize(changes, JsonOptions);
    }
}
