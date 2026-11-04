namespace TripFundPro.Domain.Entities;

/// <summary>Append-only audit trail written by the EF Core save interceptor for every change to a <c>BaseEntity</c>.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public required string EntityName { get; set; }
    public required string EntityId { get; set; }
    public Guid? EventId { get; set; }

    /// <summary>Created, Updated or Deleted.</summary>
    public required string Action { get; set; }

    /// <summary>JSON object of <c>{ "Property": { "old": …, "new": … } }</c>.</summary>
    public string? Changes { get; set; }
    public string? UserId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}
