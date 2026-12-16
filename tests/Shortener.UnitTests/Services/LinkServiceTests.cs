using Shortener.Core.Contracts;
using Shortener.Core.Domain;
using Shortener.Core.Safety;
using Shortener.Core.Services;
using Shortener.UnitTests.Support;

namespace Shortener.UnitTests.Services;

public class LinkServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeRepository _repository = new();
    private readonly FakeClock _clock = new(Now);
    private readonly FakeSecurity _security = new();
    private readonly FakeSettings _settings = new();

    [Fact]
    public async Task Create_returns_a_root_short_url()
    {
        var result = await Service().CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", null, null), null, default);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Replayed);
        Assert.Equal("http://localhost:5088/abc1234", result.Value.Link.ShortUrl);
        Assert.Equal("Active", result.Value.Link.Status);
    }

    [Fact]
    public async Task Alias_collision_is_a_conflict()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", "my-alias", null), null, default);

        var again = await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/b", "my-alias", null), null, default);

        Assert.Equal("alias_taken", again.Error.Code);
    }

    [Fact]
    public async Task Generated_collisions_retry_then_succeed()
    {
        _repository.ForceCollisions(2);
        var result = await Service(new SequenceGenerator("aaaaaaa", "bbbbbbb", "ccccccc"))
            .CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", null, null), null, default);

        Assert.Equal("ccccccc", result.Value.Link.Code);
    }

    [Fact]
    public async Task Exhausted_generation_is_retryable()
    {
        _repository.ForceCollisions(5);
        var result = await Service().CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", null, null), null, default);

        Assert.Equal("code_generation_exhausted", result.Error.Code);
    }

    [Fact]
    public async Task The_same_idempotency_key_returns_the_original_link()
    {
        var service = Service();
        var request = new CreateLinkRequest("https://example.com/a", "campaign", null);
        var first = await service.CreateAsync(Owner(), request, "idem-key-001", default);
        var second = await service.CreateAsync(Owner(), request, "idem-key-001", default);

        Assert.False(first.Value.Replayed);
        Assert.True(second.Value.Replayed);
        Assert.Equal(first.Value.Link.Code, second.Value.Link.Code);
        Assert.Equal(1, (await service.ListAsync(Owner(), 1, 20, default)).Value.TotalCount);
    }

    [Fact]
    public async Task Reusing_an_idempotency_key_for_a_different_body_conflicts()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", "campaign", null), "idem-key-001", default);

        var second = await service.CreateAsync(
            Owner(),
            new CreateLinkRequest("https://example.com/b", "campaign", null),
            "idem-key-001",
            default);

        Assert.Equal("idempotency_conflict", second.Error.Code);
    }

    [Fact]
    public async Task Resolve_distinguishes_missing_disabled_and_expired()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", "alias-1", Now.AddHours(1)), null, default);

        Assert.Equal("link_not_found", (await service.ResolveAsync("missing1", default)).Error.Code);
        Assert.True((await service.ResolveAsync("alias-1", default)).IsSuccess);

        await service.DeactivateAsync(Owner(), "alias-1", default);
        Assert.Equal("link_disabled", (await service.ResolveAsync("alias-1", default)).Error.Code);
    }

    [Fact]
    public async Task Expiry_is_computed_from_the_clock()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", "alias-1", Now.AddMinutes(5)), null, default);
        _clock.UtcNow = Now.AddMinutes(5);

        Assert.Equal("link_expired", (await service.ResolveAsync("alias-1", default)).Error.Code);
    }

    [Fact]
    public async Task Another_owner_cannot_see_or_remove_the_link()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", "alias-1", null), null, default);
        var other = OwnerId.Create("other").Value;

        Assert.Equal("link_not_found", (await service.GetAsync(other, "alias-1", default)).Error.Code);
        Assert.True((await service.DeactivateAsync(other, "alias-1", default)).IsFailure);
        Assert.True((await service.ResolveAsync("alias-1", default)).IsSuccess);
    }

    [Fact]
    public async Task A_destination_blocked_after_creation_stops_resolving()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://evil.example/phish", "alias-1", null), null, default);
        _security.DeniedHosts = ["evil.example"];

        Assert.Equal("link_blocked", (await service.ResolveAsync("alias-1", default)).Error.Code);
    }

    [Fact]
    public async Task Repeated_deactivation_succeeds()
    {
        var service = Service();
        await service.CreateAsync(Owner(), new CreateLinkRequest("https://example.com/a", "alias-1", null), null, default);

        Assert.True((await service.DeactivateAsync(Owner(), "alias-1", default)).IsSuccess);
        Assert.True((await service.DeactivateAsync(Owner(), "alias-1", default)).IsSuccess);
    }

    private LinkService Service(SequenceGenerator? generator = null)
    {
        var validator = new UrlSafetyValidator([new PrivateNetworkRule(_security), new DeniedHostRule(_security)]);
        return new LinkService(_repository, generator ?? new SequenceGenerator("abc1234"), validator, _clock, _settings);
    }

    private static OwnerId Owner() => OwnerId.Create("demo").Value;
}
