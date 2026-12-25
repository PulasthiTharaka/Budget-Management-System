using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace TripFundPro.Api.Infrastructure;

/// <summary>
/// Writes application exceptions as RFC 9457 problem details (mapping in <see cref="ProblemMapper"/>), so the Flutter
/// client can rely on one error shape.
/// </summary>
internal sealed class GlobalExceptionHandler(IProblemDetailsService problemDetails, ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        var problem = ProblemMapper.Map(exception);

        // Log the route template, not the raw path: public share-link URLs carry a secret token in the path.
        // The handler runs in a re-executed pipeline, so the original endpoint comes from the exception feature.
        var endpoint = http.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? http.GetEndpoint();
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "(no endpoint)";
        if (problem.Status >= 500) logger.LogError(exception, "Unhandled exception for {Route}", route);
        else logger.LogInformation("Request to {Route} failed with {Status}: {Message}", route, problem.Status, exception.Message);

        http.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}
