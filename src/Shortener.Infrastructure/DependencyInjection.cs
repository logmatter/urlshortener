using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shortener.Core.Abstractions;
using Shortener.Core.Safety;
using Shortener.Core.Services;
using Shortener.Infrastructure.Analytics;
using Shortener.Infrastructure.Auth;
using Shortener.Infrastructure.Caching;
using Shortener.Infrastructure.Codes;
using Shortener.Infrastructure.Diagnostics;
using Shortener.Infrastructure.Options;
using Shortener.Infrastructure.Persistence;
using Shortener.Infrastructure.Settings;
using Shortener.Infrastructure.Time;

namespace Shortener.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddShortener(this IServiceCollection services, IConfiguration configuration)
    {
        AddValidatedOptions<ShortenerOptions, ShortenerOptionsValidator>(services, configuration, ShortenerOptions.SectionName);
        AddValidatedOptions<CacheOptions, CacheOptionsValidator>(services, configuration, CacheOptions.SectionName);
        AddValidatedOptions<AnalyticsOptions, AnalyticsOptionsValidator>(services, configuration, AnalyticsOptions.SectionName);
        AddValidatedOptions<SecurityOptions, SecurityOptionsValidator>(services, configuration, SecurityOptions.SectionName);
        AddValidatedOptions<AuthOptions, AuthOptionsValidator>(services, configuration, AuthOptions.SectionName);
        AddValidatedOptions<RateLimitOptions, RateLimitOptionsValidator>(services, configuration, RateLimitOptions.SectionName);

        services.AddSingleton<IShortenerSettings, BoundShortenerSettings>();
        services.AddSingleton<ISecuritySettings, BoundSecuritySettings>();
        services.AddSingleton<ICacheSettings, BoundCacheSettings>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IShortCodeGenerator, RandomBase62Generator>();
        services.AddSingleton<IUrlSafetyRule, PrivateNetworkRule>();
        services.AddSingleton<IUrlSafetyRule, DeniedHostRule>();
        services.AddSingleton<IUrlSafetyValidator, UrlSafetyValidator>();
        services.AddSingleton<IShortenerTelemetry, ShortenerTelemetry>();
        services.AddSingleton<IApiKeyAuthenticator, ApiKeyAuthenticator>();
        services.AddSingleton<SqlitePragmaInterceptor>();
        services.AddSingleton<ILinkCache, MemoryLinkCache>();

        services.AddSingleton(sp =>
        {
            var capacity = sp.GetRequiredService<IOptions<AnalyticsOptions>>().Value.QueueCapacity;
            return new ChannelClickSink(capacity);
        });
        services.AddSingleton<IClickSink>(sp => sp.GetRequiredService<ChannelClickSink>());
        services.AddHostedService<ClickWriter>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            // Read at context creation, not while services are being registered. A value captured
            // during registration misses configuration added later, including test overrides.
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("ConnectionStrings:Default is required.");
            options.UseSqlite(connectionString, sqlite => sqlite.CommandTimeout(15));
            options.AddInterceptors(sp.GetRequiredService<SqlitePragmaInterceptor>());
        });

        services.AddScoped<ILinkStore, EfLinkRepository>();
        services.AddScoped<ILinkRepository, CachedLinkRepository>();
        services.AddScoped<IStatsRepository, EfStatsRepository>();
        services.AddScoped<LinkService>();
        services.AddScoped<StatsService>();

        return services;
    }

    public static async Task InitializeDatabaseAsync(this IServiceProvider services, IConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;

        // Touching the options runs validation before any schema change. A bad setting must
        // not leave a migrated database behind a process that then refuses to start.
        _ = provider.GetRequiredService<IOptions<ShortenerOptions>>().Value;
        _ = provider.GetRequiredService<IOptions<CacheOptions>>().Value;
        _ = provider.GetRequiredService<IOptions<AnalyticsOptions>>().Value;
        _ = provider.GetRequiredService<IOptions<SecurityOptions>>().Value;
        _ = provider.GetRequiredService<IOptions<AuthOptions>>().Value;
        _ = provider.GetRequiredService<IOptions<RateLimitOptions>>().Value;

        if (configuration.GetValue("Database:AutoMigrate", true))
        {
            await provider.GetRequiredService<AppDbContext>().Database.MigrateAsync(cancellationToken);
        }
    }

    private static void AddValidatedOptions<TOptions, TValidator>(
        IServiceCollection services,
        IConfiguration configuration,
        string section)
        where TOptions : class
        where TValidator : class, IValidateOptions<TOptions>
    {
        services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
        services.AddOptions<TOptions>()
            .Bind(configuration.GetSection(section))
            .ValidateOnStart();
    }
}
