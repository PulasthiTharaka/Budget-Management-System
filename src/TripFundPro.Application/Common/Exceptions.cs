namespace TripFundPro.Application.Common;

/// <summary>404 – the resource does not exist, or the caller is not allowed to know it exists.</summary>
public sealed class NotFoundException(string resource, object key)
    : Exception($"{resource} '{key}' was not found.");

/// <summary>403 – the caller is a member but lacks the role required for this action.</summary>
public sealed class ForbiddenException(string message = "You do not have permission to perform this action.")
    : Exception(message);

/// <summary>409 – optimistic concurrency failure or idempotency key clash.</summary>
public sealed class ConflictException(string message) : Exception(message);
