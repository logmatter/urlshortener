using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Shortener.Api.Http;
using Shortener.Infrastructure.Options;

namespace Shortener.Api.Configuration;

public static class RateLimitConfiguration
{
    public const string Writes = "writes";
    public const string Reads = "reads";
    public const string Resolves = "resolves";

    public static IServiceCollection AddShortenerRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRejectedAsync;
            options.AddPolicy(Writes, http => Partition(http, Writes, static limits => limits.WritesPerMinute));
            options.AddPolicy(Reads, http => Partition(http, Reads, static limits => limits.ReadsPerMinute));
            options.AddPolicy(Resolves, http => Partition(http, Resolves, static limits => limits.ResolvesPerMinute, byApiKey: false));
        });

        return services;
    }

    private static RateLimitPartition<string> Partition(
        HttpContext http,
        string policy,
        Func<RateLimitOptions, int> permit,
        bool byApiKey = true)
    {
        // CurrentValue is read when the partition is created, which is on a request.
        // Reading it while AddRateLimiter runs would freeze the defaults and ignore overrides.
        var limits = http.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue;
        var identity = byApiKey ? CallerKey(http) : "ip:" + RemoteIp(http);
        var max = permit(limits);
        return RateLimitPartition.GetFixedWindowLimiter(
            $"{policy}:{identity}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = max,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    private static string CallerKey(HttpContext http)
    {
        if (http.Request.Headers.TryGetValue("X-Api-Key", out var key)
            && key.Count == 1
            && !string.IsNullOrWhiteSpace(key.ToString()))
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
            return "key:" + hash;
        }

        return "ip:" + RemoteIp(http);
    }

    private static string RemoteIp(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds)
                .ToString(CultureInfo.InvariantCulture);
        }

        await Results.Problem(
            title: "Too many requests",
            detail: "The rate limit has been exceeded. Retry after the indicated delay.",
            statusCode: StatusCodes.Status429TooManyRequests,
            extensions: ProblemResults.Extensions(http, "rate_limited")).ExecuteAsync(http);
    }
}
