using Shortener.Api.Auth;
using Shortener.Api.Configuration;
using Shortener.Api.Http;
using Shortener.Core.Common;
using Shortener.Core.Contracts;
using Shortener.Core.Services;
using Shortener.Infrastructure.Diagnostics;

namespace Shortener.Api.Endpoints;

public static class LinkEndpoints
{
    public static IEndpointRouteBuilder MapLinkEndpoints(this IEndpointRouteBuilder app)
    {
        var links = app.MapGroup("/api/v1/links")
            .WithTags("Links")
            .AddEndpointFilter<ApiKeyFilter>();

        links.MapPost("/", CreateAsync)
            .RequireRateLimiting(RateLimitConfiguration.Writes)
            .WithName("CreateLink")
            .WithSummary("Creates a short link for the authenticated owner.")
            .Produces<LinkResponse>(StatusCodes.Status201Created)
            .Produces<LinkResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        links.MapGet("/", ListAsync)
            .RequireRateLimiting(RateLimitConfiguration.Reads)
            .WithName("ListLinks")
            .WithSummary("Lists the caller's links, newest first.")
            .Produces<PagedResponse<LinkResponse>>();

        links.MapGet("/{code}", GetAsync)
            .RequireRateLimiting(RateLimitConfiguration.Reads)
            .WithName("GetLink")
            .WithSummary("Returns one of the caller's links. Does not record a click.")
            .Produces<LinkResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        links.MapDelete("/{code}", DeactivateAsync)
            .RequireRateLimiting(RateLimitConfiguration.Writes)
            .WithName("DeactivateLink")
            .WithSummary("Deactivates a link. Repeating the call is still success.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateLinkRequest request,
        HttpContext http,
        LinkService links,
        IShortenerTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        string? idempotencyKey = null;
        if (http.Request.Headers.TryGetValue("Idempotency-Key", out var values))
        {
            if (values.Count != 1)
            {
                return Error.Validation(
                    "idempotency_key_invalid",
                    "Send a single Idempotency-Key header.").FromError(http);
            }

            idempotencyKey = values.ToString();
        }

        var result = await links.CreateAsync(OwnerContext.Get(http), request, idempotencyKey, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.FromError(http);
        }

        var created = result.Value;
        if (!created.Replayed)
        {
            telemetry.LinkCreated(created.Link.IsCustom);
        }

        http.Response.Headers.CacheControl = "no-store";
        if (created.Replayed)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            return Results.Ok(created.Link);
        }

        return Results.Created($"/api/v1/links/{created.Link.Code}", created.Link);
    }

    private static async Task<IResult> ListAsync(
        HttpContext http,
        LinkService links,
        CancellationToken cancellationToken,
        int? page = null,
        int? pageSize = null)
    {
        var result = await links.ListAsync(OwnerContext.Get(http), page, pageSize, cancellationToken);
        http.Response.Headers.CacheControl = "no-store";
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.FromError(http);
    }

    private static async Task<IResult> GetAsync(
        string code,
        HttpContext http,
        LinkService links,
        CancellationToken cancellationToken)
    {
        var result = await links.GetAsync(OwnerContext.Get(http), code, cancellationToken);
        http.Response.Headers.CacheControl = "no-store";
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.FromError(http);
    }

    private static async Task<IResult> DeactivateAsync(
        string code,
        HttpContext http,
        LinkService links,
        CancellationToken cancellationToken)
    {
        var result = await links.DeactivateAsync(OwnerContext.Get(http), code, cancellationToken);
        return result.IsSuccess ? Results.NoContent() : result.Error.FromError(http);
    }
}
