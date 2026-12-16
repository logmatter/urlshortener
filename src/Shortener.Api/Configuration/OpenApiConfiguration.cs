using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Shortener.Api.Configuration;

internal sealed class DocumentInfoTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "URL Shortener API",
            Version = "v1",
            Description =
                "Create an owned short link, redirect visitors with HTTP 302, and read click totals.\n\n"
                + "Management endpoints require the `X-Api-Key` header. "
                + "`GET /{code}` redirects and does not require a key. "
                + "`GET /api/v1/resolve/{code}` returns the same decision as JSON for API clients.\n\n"
                + "Errors are RFC 9457 problem documents with a stable `code` and `correlationId`. "
                + "Branch on `code`. `detail` is prose and may change."
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["ApiKey"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            Name = "X-Api-Key",
            In = ParameterLocation.Header,
            Description = "Owner API key. Required on /api/v1/links."
        };

        return Task.CompletedTask;
    }
}

public static class OpenApiConfiguration
{
    public static IServiceCollection AddShortenerOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options => options.AddDocumentTransformer<DocumentInfoTransformer>());

    public static bool OpenApiEnabled(this WebApplication app) =>
        app.Configuration.GetValue("OpenApi:Enabled", app.Environment.IsDevelopment());

    public static WebApplication MapShortenerOpenApi(this WebApplication app)
    {
        if (!app.OpenApiEnabled())
        {
            return app;
        }

        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "URL Shortener v1");
            options.RoutePrefix = "swagger";
            options.DocumentTitle = "URL Shortener API";
            options.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.List);
        });

        return app;
    }
}
