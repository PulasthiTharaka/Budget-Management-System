using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;

namespace TripFundPro.Api.Infrastructure;

/// <summary>
/// Maps application exceptions to RFC 9457 problem details, so the Flutter client can rely on one error shape:
/// 400 validation · 403 forbidden · 404 not found · 409 conflict · 422 business rule · 500 unexpected.
/// </summary>
internal sealed class GlobalExceptionHandler(IProblemDetailsService problemDetails, ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        ProblemDetails problem = exception switch
        {
            ValidationException v => new ValidationProblemDetails(
                v.Errors.GroupBy(e => e.PropertyName).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray()))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "One or more validation errors occurred.",
            },
            BadHttpRequestException b => Problem(StatusCodes.Status400BadRequest, "Bad request", b.Message),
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

        if (problem.Status >= 500) logger.LogError(exception, "Unhandled exception for {Path}", http.Request.Path);
        else logger.LogInformation("Request to {Path} failed with {Status}: {Message}", http.Request.Path, problem.Status, exception.Message);

        http.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static ProblemDetails Problem(int status, string title, string detail) => new() { Status = status, Title = title, Detail = detail };
}
