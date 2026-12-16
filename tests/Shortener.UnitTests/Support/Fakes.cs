using Shortener.Core.Abstractions;
using Shortener.Core.Domain;

namespace Shortener.UnitTests.Support;

internal sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}

internal sealed class FakeSettings : IShortenerSettings
{
    public string BaseUrl { get; set; } = "http://localhost:5088";

    public int CodeLength { get; set; } = 7;

    public int MaxGenerationAttempts { get; set; } = 3;

    public int DefaultPageSize { get; set; } = 20;

    public int MaxPageSize { get; set; } = 100;
}

internal sealed class FakeSecurity : ISecuritySettings
{
    public bool AllowPrivateNetworkTargets { get; set; }

    public IReadOnlyList<string> DeniedHosts { get; set; } = [];
}

internal sealed class SequenceGenerator(params string[] codes) : IShortCodeGenerator
{
    private int _index;

    public ShortCode Next()
    {
        var code = codes[Math.Min(_index, codes.Length - 1)];
        _index++;
        return ShortCode.FromPersisted(code);
    }
}

internal sealed class FakeRepository : ILinkRepository
{
    private readonly List<ShortLink> _links = [];
    private readonly Dictionary<(string Owner, string Key), (string Hash, string Code)> _keys = new();
    private int _forcedCollisions;

    public void ForceCollisions(int count) => _forcedCollisions = count;

    public Task<ShortLink?> GetByCodeAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(_links.FirstOrDefault(link => link.Code == code));

    public Task<CreateLinkOutcome> AddAsync(ShortLink link, IdempotencyClaim? claim, CancellationToken cancellationToken)
    {
        if (claim is { } idempotency && _keys.TryGetValue((idempotency.OwnerId, idempotency.Key), out var existing))
        {
            if (!string.Equals(existing.Hash, idempotency.RequestHash, StringComparison.Ordinal))
            {
                return Task.FromResult(CreateLinkOutcome.IdempotencyConflict());
            }

            return Task.FromResult(CreateLinkOutcome.Replay(_links.First(item => item.Code == existing.Code)));
        }

        if (!link.IsCustom && _forcedCollisions > 0)
        {
            _forcedCollisions--;
            return Task.FromResult(CreateLinkOutcome.CodeCollision());
        }

        if (_links.Any(item => item.Code == link.Code))
        {
            return Task.FromResult(link.IsCustom ? CreateLinkOutcome.AliasTaken() : CreateLinkOutcome.CodeCollision());
        }

        link.AssignId(_links.Count + 1);
        _links.Add(link);
        if (claim is { } stored)
        {
            _keys[(stored.OwnerId, stored.Key)] = (stored.RequestHash, link.Code);
        }

        return Task.FromResult(CreateLinkOutcome.Created(link));
    }

    public Task<DeactivateOutcome> DeactivateAsync(string code, string ownerId, CancellationToken cancellationToken)
    {
        var link = _links.FirstOrDefault(item => item.Code == code && item.OwnerId == ownerId);
        if (link is null)
        {
            return Task.FromResult(DeactivateOutcome.NotFound);
        }

        if (!link.IsActive)
        {
            return Task.FromResult(DeactivateOutcome.AlreadyInactive);
        }

        var replacement = ShortLink.Restore(
            link.Id, link.OwnerId, link.Code, link.TargetUrl, false, link.IsCustom, link.CreatedAt, link.ExpiresAt);
        _links[_links.IndexOf(link)] = replacement;
        return Task.FromResult(DeactivateOutcome.Deactivated);
    }

    public Task<Page<ShortLink>> ListByOwnerAsync(string ownerId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var owned = _links.Where(link => link.OwnerId == ownerId).ToArray();
        var items = owned.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return Task.FromResult(new Page<ShortLink>(items, page, pageSize, owned.Length));
    }
}
