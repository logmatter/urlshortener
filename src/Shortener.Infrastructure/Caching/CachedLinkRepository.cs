using Shortener.Core.Abstractions;
using Shortener.Core.Domain;
using Shortener.Infrastructure.Diagnostics;
using Shortener.Infrastructure.Persistence;

namespace Shortener.Infrastructure.Caching;

/// <summary>
/// Read-through cache in front of the link store. Invalidation happens after the write
/// commits, inside the method that performed it, so a successful change cannot forget to
/// drop the stale entry. A missing code is cached briefly so guessing codes cannot turn
/// into a database read on every guess.
/// </summary>
public sealed class CachedLinkRepository(ILinkStore inner, ILinkCache cache, IShortenerTelemetry telemetry) : ILinkRepository
{
    public async Task<ShortLink?> GetByCodeAsync(string code, CancellationToken cancellationToken)
    {
        if (cache.TryGet(code, out var cached))
        {
            telemetry.CacheLookup(cached is null ? "negative" : "hit");
            return cached;
        }

        telemetry.CacheLookup("miss");
        var link = await inner.GetByCodeAsync(code, cancellationToken);
        cache.Set(code, link);
        return link;
    }

    public async Task<CreateLinkOutcome> AddAsync(
        ShortLink link,
        IdempotencyClaim? claim,
        CancellationToken cancellationToken)
    {
        var outcome = await inner.AddAsync(link, claim, cancellationToken);
        if (outcome.Link is not null)
        {
            cache.Remove(outcome.Link.Code);
        }

        return outcome;
    }

    public async Task<DeactivateOutcome> DeactivateAsync(
        string code,
        string ownerId,
        CancellationToken cancellationToken)
    {
        var outcome = await inner.DeactivateAsync(code, ownerId, cancellationToken);
        if (outcome != DeactivateOutcome.NotFound)
        {
            cache.Remove(code);
        }

        return outcome;
    }

    public Task<Page<ShortLink>> ListByOwnerAsync(
        string ownerId,
        int page,
        int pageSize,
        CancellationToken cancellationToken) =>
        inner.ListByOwnerAsync(ownerId, page, pageSize, cancellationToken);
}
