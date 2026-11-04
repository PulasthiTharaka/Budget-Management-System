namespace TripFundPro.Domain.Common;

/// <summary>
/// Base type for every aggregate/entity that is persisted, audited, soft-deleted and synced to mobile clients.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Id</b> is a client-generatable GUID (v7, time-ordered → index friendly). The Flutter app creates records
/// offline with its own ids, and the API treats a repeated id as an idempotent replay.</item>
/// <item><b>RowVersion</b> is a SQL Server <c>rowversion</c>. It doubles as the optimistic-concurrency token and as the
/// monotonically increasing cursor for delta sync (see <c>SyncService</c>).</item>
/// <item><b>IsDeleted</b> rows are never physically removed, so they act as sync tombstones.</item>
/// </list>
/// </remarks>
public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }

    /// <summary>Database-generated rowversion (concurrency token + sync cursor).</summary>
    public ulong RowVersion { get; set; }
}
