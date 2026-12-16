using Shortener.Core.Domain;
using Shortener.Core.Safety;
using Shortener.UnitTests.Support;

namespace Shortener.UnitTests.Safety;

public class SafetyTests
{
    [Theory]
    [InlineData("http://127.0.0.1/latest")]
    [InlineData("http://10.1.2.3/")]
    [InlineData("http://192.168.1.10/")]
    [InlineData("http://172.16.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://[::1]/")]
    [InlineData("http://localhost:3000/")]
    [InlineData("http://metadata.google.internal/")]
    public void Non_public_destinations_are_refused(string raw)
    {
        var result = Validator().Validate(TargetUrl.Create(raw).Value);

        Assert.Equal("url_private_target", result.Error.Code);
    }

    [Fact]
    public void A_public_https_url_is_allowed()
    {
        var result = Validator().Validate(TargetUrl.Create("https://example.com/docs").Value);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Development_can_opt_in_to_private_targets()
    {
        var result = Validator(allowPrivate: true).Validate(TargetUrl.Create("http://localhost:3000/").Value);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Denied_hosts_match_the_name_and_its_subdomains()
    {
        var validator = Validator(denied: ["evil.example"]);

        Assert.Equal("url_denied_host", validator.Validate(TargetUrl.Create("https://evil.example/a").Value).Error.Code);
        Assert.Equal("url_denied_host", validator.Validate(TargetUrl.Create("https://a.evil.example/a").Value).Error.Code);
        Assert.True(validator.Validate(TargetUrl.Create("https://notevil.example/a").Value).IsSuccess);
    }

    private static UrlSafetyValidator Validator(bool allowPrivate = false, string[]? denied = null) =>
        new([
            new PrivateNetworkRule(new FakeSecurity { AllowPrivateNetworkTargets = allowPrivate, DeniedHosts = denied ?? [] }),
            new DeniedHostRule(new FakeSecurity { DeniedHosts = denied ?? [] })
        ]);
}
