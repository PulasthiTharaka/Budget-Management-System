using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TripFundPro.Api.Infrastructure;

/// <summary>Adds API info and the JWT bearer scheme to the generated OpenAPI document (used by Swagger UI).</summary>
internal sealed class OpenApiDocumentSetup : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "TripFund Pro API",
            Version = "v1",
            Description = """
                REST API for trip & event fund management (events, members, advances, expenses, receipts, settlements,
                reports and offline delta sync).

                * Authenticate with `POST /api/auth/login` and send `Authorization: Bearer <accessToken>`.
                * Enums are serialized as strings. Dates are `yyyy-MM-dd`; timestamps are ISO-8601 UTC.
                * Creates accept an optional client-generated `id` (GUID) and are idempotent, for offline outbox replay.
                * Updates accept `rowVersion`; a stale version returns **409 Conflict**.
                * Errors use RFC 9457 problem details.
                """,
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Paste the accessToken returned by /api/auth/login.",
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
        });
        return Task.CompletedTask;
    }
}
