using Shortener.Api.Configuration;
using Shortener.Api.Http;
using Shortener.Core.Abstractions;
using Shortener.Core.Common;
using Shortener.Core.Contracts;
using Shortener.Core.Services;
using Shortener.Infrastructure.Analytics;
using Shortener.Infrastructure.Diagnostics;

namespace Shortener.Api.Endpoints;

public static class ResolveEndpoints
{
    public static IEndpointRouteBuilder MapResolveEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/resolve/{code}", ResolveJsonAsync)
            .RequireRateLimiting(RateLimitConfiguration.Resolves)
            .WithTags("Resolve")
            .WithName("ResolveJson")
            .WithSummary("Returns the destination as JSON and records a click.")
            .Produces<ResolveResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // Registered last. Literal routes still outrank this parameter route.
        app.MapGet("/{code}", RedirectAsync)
            .RequireRateLimiting(RateLimitConfiguration.Resolves)
            .WithTags("Resolve")
            .WithName("Redirect")
            .WithSummary("Redirects to the destination with HTTP 302.")
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<IResult> ResolveJsonAsync(
        string code,
        HttpContext http,
        LinkService links,
        IClickSink clicks,
        IClock clock,
        IShortenerTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        var result = await links.ResolveAsync(code, cancellationToken);
        if (result.IsFailure)
        {
            RecordFailure(telemetry, result.Error);
            return result.Error.FromError(http);
        }

        RecordClick(clicks, telemetry, result.Value.LinkId, clock);
        telemetry.Resolved("served");
        http.Response.Headers.CacheControl = "no-store, no-cache";
        return Results.Ok(new ResolveResponse(result.Value.TargetUrl));
    }

    private static async Task<IResult> RedirectAsync(
        string code,
        HttpContext http,
        LinkService links,
        IClickSink clicks,
        IClock clock,
        IShortenerTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        var result = await links.ResolveAsync(code, cancellationToken);
        if (result.IsFailure)
        {
            RecordFailure(telemetry, result.Error);
            return result.Error.FromError(http);
        }

        RecordClick(clicks, telemetry, result.Value.LinkId, clock);
        telemetry.Resolved("served");
        http.Response.Headers.CacheControl = "no-store, no-cache";

        // 302, not 301: browsers and intermediaries cache a permanent redirect, which would
        // keep sending people to a link after it was deactivated or expired.
        // 302, not 307: a short link is a navigation. A preserved POST must not be replayed
        // at the destination.
        return Results.Redirect(result.Value.TargetUrl, permanent: false);
    }

    private static void RecordClick(IClickSink clicks, IShortenerTelemetry telemetry, long linkId, IClock clock)
    {
        if (clicks.TryRecord(new ClickNotice(linkId, clock.UtcNow)))
        {
            telemetry.ClickEnqueued();
            return;
        }

        telemetry.ClickDropped();
    }

    private static void RecordFailure(IShortenerTelemetry telemetry, Error error) =>
        telemetry.Resolved(error.Type == ErrorType.NotFound ? "not_found" : "gone");
}
