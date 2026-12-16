using Shortener.Api.Auth;
using Shortener.Api.Configuration;
using Shortener.Api.Http;
using Shortener.Core.Contracts;
using Shortener.Core.Services;

namespace Shortener.Api.Endpoints;

public static class StatsEndpoints
{
    public static IEndpointRouteBuilder MapStatsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/links/{code}/stats", GetAsync)
            .RequireRateLimiting(RateLimitConfiguration.Reads)
            .AddEndpointFilter<ApiKeyFilter>()
            .WithTags("Stats")
            .WithName("GetStats")
            .WithSummary("Returns all-time clicks and a daily series for a window of at most 366 days.")
            .Produces<StatsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> GetAsync(
        string code,
        DateOnly? from,
        DateOnly? to,
        HttpContext http,
        StatsService stats,
        CancellationToken cancellationToken)
    {
        var result = await stats.GetAsync(OwnerContext.Get(http), code, from, to, cancellationToken);
        http.Response.Headers.CacheControl = "no-store";
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.FromError(http);
    }
}
