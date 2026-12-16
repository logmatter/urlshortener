using Microsoft.Extensions.Caching.Memory;
using Shortener.Core.Domain;
using Shortener.Infrastructure.Settings;

namespace Shortener.Infrastructure.Caching;

public interface ILinkCache
{
    bool TryGet(string code, out ShortLink? link);

    void Set(string code, ShortLink? link);

    void Remove(string code);
}

public sealed class MemoryLinkCache : ILinkCache
{
    private readonly MemoryCache _cache;
    private readonly ICacheSettings _settings;

    public MemoryLinkCache(ICacheSettings settings)
    {
        _settings = settings;
        _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = settings.MaxEntries });
    }

    public bool TryGet(string code, out ShortLink? link)
    {
        if (_cache.TryGetValue(code, out CacheItem? item) && item is not null)
        {
            link = item.Link;
            return true;
        }

        link = null;
        return false;
    }

    public void Set(string code, ShortLink? link)
    {
        var ttl = link is null ? _settings.MissingTtl : _settings.LinkTtl;
        _cache.Set(code, new CacheItem(link), new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl,
            Size = 1
        });
    }

    public void Remove(string code) => _cache.Remove(code);

    private sealed record CacheItem(ShortLink? Link);
}
