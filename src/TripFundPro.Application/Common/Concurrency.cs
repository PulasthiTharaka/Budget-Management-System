using TripFundPro.Domain.Common;

namespace TripFundPro.Application.Common;

internal static class Concurrency
{
    /// <summary>
    /// Rejects the update when the client edited a stale copy. EF Core additionally checks the rowversion on SAVE,
    /// which catches a concurrent write between this read and the save (mapped to 409 by the API as well).
    /// </summary>
    public static void EnsureVersion(BaseEntity entity, ulong? expectedRowVersion)
    {
        if (expectedRowVersion is { } v && v != entity.RowVersion)
            throw new ConflictException("The record was changed by someone else. Reload it and try again.");
    }
}
