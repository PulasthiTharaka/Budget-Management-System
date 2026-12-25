using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;

namespace TripFundPro.Api.Infrastructure;

/// <summary>
/// The single exception → RFC 9457 mapping, used by <see cref="GlobalExceptionHandler"/> for REST calls and by the
/// batch sync push for each operation, so both report errors identically:
/// 400 validation · 403 forbidden · 404 not found · 409 conflict · 422 business rule · 500 unexpected.
/// </summary>
internal static class ProblemMapper
{
    public static ProblemDetails Map(Exception exception) => exception switch
    {
        ValidationException v => new ValidationProblemDetails(
            v.Errors.GroupBy(e => e.PropertyName).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray()))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
            Detail = string.Join(" ", v.Errors.Select(e => e.ErrorMessage).Distinct()),
        },
        BadHttpRequestException b => Problem(StatusCodes.Status400BadRequest, "Bad request", b.Message),
        System.Text.Json.JsonException j => Problem(StatusCodes.Status400BadRequest, "Bad request", $"The payload is not valid JSON for this operation: {j.Message}"),
        NotFoundException n => Problem(StatusCodes.Status404NotFound, "Not found", n.Message),
        ForbiddenException f => Problem(StatusCodes.Status403Forbidden, "Forbidden", f.Message),
        ConflictException c => Problem(StatusCodes.Status409Conflict, "Conflict", c.Message),
        DbUpdateConcurrencyException => Problem(StatusCodes.Status409Conflict, "Conflict",
            "The record was changed by someone else. Reload it and try again."),
        DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } } => Problem(StatusCodes.Status409Conflict,
            "Conflict", "A record with the same key already exists."),
        DomainException d => Problem(StatusCodes.Status422UnprocessableEntity, "Business rule violated", d.Message),
        _ => Problem(StatusCodes.Status500InternalServerError, "Unexpected error", "An unexpected error occurred."),
    };

    private static ProblemDetails Problem(int status, string title, string detail) => new() { Status = status, Title = title, Detail = detail };
}
