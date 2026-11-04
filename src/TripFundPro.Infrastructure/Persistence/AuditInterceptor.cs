using System.Text.Json;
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
        [nameof(BaseEntity.RowVersion), nameof(BaseEntity.UpdatedAt), nameof(BaseEntity.UpdatedBy), nameof(BaseEntity.CreatedAt), nameof(BaseEntity.CreatedBy)];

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
                    logs.Add(Log(entry, "Updated", now, userId));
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
            if (action == "Created") changes[p.Metadata.Name] = p.CurrentValue;
            else if (action == "Updated" && p.IsModified && !Equals(p.OriginalValue, p.CurrentValue))
                changes[p.Metadata.Name] = new { old = p.OriginalValue, @new = p.CurrentValue };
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
                _ => null,
            },
            Action = action,
            Changes = action == "Deleted" ? null : JsonSerializer.Serialize(changes),
            UserId = userId,
            Timestamp = now,
        };
    }
}
