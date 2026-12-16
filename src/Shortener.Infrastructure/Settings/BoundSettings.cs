using Microsoft.Extensions.Options;
using Shortener.Core.Abstractions;
using Shortener.Infrastructure.Options;

namespace Shortener.Infrastructure.Settings;

public sealed class BoundShortenerSettings(IOptionsMonitor<ShortenerOptions> options) : IShortenerSettings
{
    public string BaseUrl => options.CurrentValue.BaseUrl;

    public int CodeLength => options.CurrentValue.CodeLength;

    public int MaxGenerationAttempts => options.CurrentValue.MaxGenerationAttempts;

    public int DefaultPageSize => options.CurrentValue.DefaultPageSize;

    public int MaxPageSize => options.CurrentValue.MaxPageSize;
}

public sealed class BoundSecuritySettings(IOptionsMonitor<SecurityOptions> options) : ISecuritySettings
{
    public bool AllowPrivateNetworkTargets => options.CurrentValue.AllowPrivateNetworkTargets;

    public IReadOnlyList<string> DeniedHosts => options.CurrentValue.DeniedHosts;
}

public interface ICacheSettings
{
    TimeSpan LinkTtl { get; }

    TimeSpan MissingTtl { get; }

    int MaxEntries { get; }
}

public sealed class BoundCacheSettings(IOptionsMonitor<CacheOptions> options) : ICacheSettings
{
    public TimeSpan LinkTtl => TimeSpan.FromSeconds(options.CurrentValue.LinkTtlSeconds);

    public TimeSpan MissingTtl => TimeSpan.FromSeconds(options.CurrentValue.MissingTtlSeconds);

    public int MaxEntries => options.CurrentValue.MaxEntries;
}
