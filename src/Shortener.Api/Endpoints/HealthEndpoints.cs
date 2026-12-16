using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Shortener.Infrastructure.Analytics;
using Shortener.Infrastructure.Options;
using Shortener.Infrastructure.Persistence;

namespace Shortener.Api.Endpoints;

public static class HealthEndpoints
{
    public static IServiceCollection AddShortenerHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck("live", () => HealthCheckResult.Healthy(), tags: ["live"])
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<ClickQueueHealthCheck>("click-queue", tags: ["ready"]);
        return services;
    }

    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("live")
        }).WithTags("Health").WithSummary("Process is running. Does not check dependencies.");

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
            }
        }).WithTags("Health").WithSummary("Database is reachable. A deep click queue is degraded, not unready.");

        return app;
    }
}

public sealed class DatabaseHealthCheck(IServiceScopeFactory scopes, ILogger<DatabaseHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await database.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Database is unreachable.");
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Database readiness check failed");
            return HealthCheckResult.Unhealthy("Database is unreachable.");
        }
    }
}

public sealed class ClickQueueHealthCheck(IClickSink sink, IOptionsMonitor<AnalyticsOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        var depth = sink.Depth;
        return Task.FromResult(depth >= options.CurrentValue.DegradedQueueDepth
            ? HealthCheckResult.Degraded($"Click queue depth is {depth}.")
            : HealthCheckResult.Healthy());
    }
}
