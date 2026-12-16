using Shortener.Core.Domain;

namespace Shortener.UnitTests.Domain;

public class ShortCodeTests
{
    [Theory]
    [InlineData("api")]
    [InlineData("health")]
    [InlineData("swagger")]
    public void Reserved_words_are_rejected_before_the_length_rule(string code)
    {
        var result = ShortCode.Create(code);

        Assert.True(result.IsFailure);
        Assert.Equal("code_reserved", result.Error.Code);
    }

    [Fact]
    public void Format_errors_name_the_shape_rule()
    {
        var result = ShortCode.Create("bad code");

        Assert.Equal("code_format_invalid", result.Error.Code);
    }

    [Fact]
    public void Codes_are_case_sensitive()
    {
        Assert.NotEqual(ShortCode.Create("Abcd").Value, ShortCode.Create("abcd").Value);
    }
}

public class TargetUrlTests
{
    [Fact]
    public void Fragment_is_preserved()
    {
        var url = TargetUrl.Create("https://example.com/docs?q=1#section").Value;

        Assert.EndsWith("#section", url.AbsoluteUri);
        Assert.Equal("example.com", url.Host);
    }

    [Theory]
    [InlineData("javascript:alert(1)", "url_scheme")]
    [InlineData("https://user:secret@example.com", "url_userinfo")]
    [InlineData("not a url", "url_invalid")]
    [InlineData("", "url_required")]
    public void Unsafe_or_unusable_urls_are_rejected(string raw, string code)
    {
        var result = TargetUrl.Create(raw);

        Assert.True(result.IsFailure);
        Assert.Equal(code, result.Error.Code);
    }
}

public class ShortLinkTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Disabled_wins_over_expiry()
    {
        var link = Link(expiresAt: Now.AddMinutes(-1), active: false);

        Assert.Equal(LinkStatus.Disabled, link.StatusAt(Now));
    }

    [Fact]
    public void Expiry_is_inclusive()
    {
        var link = Link(expiresAt: Now, active: true);

        Assert.Equal(LinkStatus.Expired, link.StatusAt(Now));
        Assert.False(link.IsResolvableAt(Now));
    }

    [Fact]
    public void A_future_expiry_stays_active()
    {
        Assert.Equal(LinkStatus.Active, Link(Now.AddMinutes(1), true).StatusAt(Now));
    }

    private static ShortLink Link(DateTimeOffset? expiresAt, bool active)
    {
        var created = ShortLink.Create(
            OwnerId.Create("demo").Value,
            ShortCode.Create("abcd").Value,
            TargetUrl.Create("https://example.com").Value,
            false,
            Now.AddDays(-1),
            expiresAt);

        return active
            ? created
            : ShortLink.Restore(1, created.OwnerId, created.Code, created.TargetUrl, false, false, created.CreatedAt, created.ExpiresAt);
    }
}
