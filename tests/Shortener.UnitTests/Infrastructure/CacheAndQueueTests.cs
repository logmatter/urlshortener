using System.Data.Common;
using Shortener.Api.Http;
using Shortener.Core.Abstractions;
using Shortener.Core.Domain;
using Shortener.Core.Services;
using Shortener.Infrastructure.Analytics;
using Shortener.Infrastructure.Caching;
using Shortener.Infrastructure.Diagnostics;
using Shortener.Infrastructure.Options;
using Shortener.Infrastructure.Persistence;
using Shortener.Infrastructure.Settings;
using Shortener.UnitTests.Support;

namespace Shortener.UnitTests.Infrastructure;

public class CacheAndQueueTests
{
    [Fact]
    public async Task A_second_read_does_not_hit_the_store()
    {
        var inner = new CountingStore();
        var repository = new CachedLinkRepository(inner, new MemoryLinkCache(new StaticCacheSettings()), new NoTelemetry());

        Assert.Null(await repository.GetByCodeAsync("abcd123", default));
        Assert.Null(await repository.GetByCodeAsync("abcd123", default));
        Assert.Equal(1, inner.Reads);
    }

    [Fact]
    public async Task Deactivate_drops_the_cached_link()
    {
        var inner = new CountingStore();
        var link = ShortLink.Create(
            OwnerId.Create("demo").Value,
            ShortCode.Create("abcd").Value,
            TargetUrl.Create("https://example.com").Value,
            false,
            DateTimeOffset.UnixEpoch,
            null);
        await inner.AddAsync(link, null, default);
        var repository = new CachedLinkRepository(inner, new MemoryLinkCache(new StaticCacheSettings()), new NoTelemetry());

        Assert.NotNull(await repository.GetByCodeAsync("abcd", default));
        Assert.NotNull(await repository.GetByCodeAsync("abcd", default));
        Assert.Equal(1, inner.Reads);

        await repository.DeactivateAsync("abcd", "demo", default);
        var reread = await repository.GetByCodeAsync("abcd", default);

        Assert.Equal(2, inner.Reads);
        Assert.NotNull(reread);
        Assert.False(reread!.IsResolvableAt(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void A_full_queue_refuses_the_click_instead_of_pretending_to_accept_it()
    {
        var sink = new ChannelClickSink(1);
        var click = new ClickNotice(1, DateTimeOffset.UnixEpoch);

        Assert.True(sink.TryRecord(click));
        Assert.False(sink.TryRecord(click));
        Assert.Equal(1, sink.Depth);
    }

    [Fact]
    public void Database_failures_are_retryable_and_other_faults_are_not()
    {
        Assert.Equal(503, ProblemResults.MapException(new InvalidOperationException("bug", new TestDbException())).Status);
        Assert.Equal("dependency_unavailable", ProblemResults.MapException(new TimeoutException()).Code);
        Assert.Equal(500, ProblemResults.MapException(new InvalidOperationException("bug")).Status);
    }

    [Fact]
    public void Core_does_not_reference_the_host_or_the_database()
    {
        var names = typeof(LinkService).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();

        Assert.DoesNotContain(names, name =>
            name!.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Extensions", StringComparison.Ordinal));
    }

    [Fact]
    public void Startup_rejects_a_base_url_with_a_path_and_an_empty_key_list()
    {
        var shortener = new ShortenerOptionsValidator().Validate(null, new ShortenerOptions
        {
            BaseUrl = "https://sho.rt/app",
            CodeLength = 7,
            MaxGenerationAttempts = 3,
            DefaultPageSize = 20,
            MaxPageSize = 100
        });
        var auth = new AuthOptionsValidator().Validate(null, new AuthOptions());

        Assert.False(shortener.Succeeded);
        Assert.False(auth.Succeeded);
        Assert.Contains("refuses to start", auth.FailureMessage, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TestDbException() : DbException("database unavailable");

    private sealed class StaticCacheSettings : ICacheSettings
    {
        public TimeSpan LinkTtl => TimeSpan.FromMinutes(5);

        public TimeSpan MissingTtl => TimeSpan.FromSeconds(30);

        public int MaxEntries => 100;
    }

    private sealed class NoTelemetry : IShortenerTelemetry
    {
        public void CacheLookup(string result) { }
        public void ClickEnqueued() { }
        public void ClickDropped() { }
        public void ClickPersisted(int count) { }
        public void ClickPersistFailed(int count) { }
        public void LinkCreated(bool custom) { }
        public void Resolved(string result) { }
    }

    private sealed class CountingStore : ILinkStore
    {
        private readonly Dictionary<string, ShortLink> _links = new(StringComparer.Ordinal);

        public int Reads { get; private set; }

        public Task<ShortLink?> GetByCodeAsync(string code, CancellationToken cancellationToken)
        {
            Reads++;
            _links.TryGetValue(code, out var link);
            return Task.FromResult(link);
        }

        public Task<CreateLinkOutcome> AddAsync(ShortLink link, IdempotencyClaim? claim, CancellationToken cancellationToken)
        {
            link.AssignId(_links.Count + 1);
            _links[link.Code] = link;
            return Task.FromResult(CreateLinkOutcome.Created(link));
        }

        public Task<DeactivateOutcome> DeactivateAsync(string code, string ownerId, CancellationToken cancellationToken)
        {
            if (!_links.TryGetValue(code, out var link) || link.OwnerId != ownerId)
            {
                return Task.FromResult(DeactivateOutcome.NotFound);
            }

            _links[code] = ShortLink.Restore(
                link.Id, link.OwnerId, link.Code, link.TargetUrl, false, link.IsCustom, link.CreatedAt, link.ExpiresAt);
            return Task.FromResult(DeactivateOutcome.Deactivated);
        }

        public Task<Page<ShortLink>> ListByOwnerAsync(string ownerId, int page, int pageSize, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
