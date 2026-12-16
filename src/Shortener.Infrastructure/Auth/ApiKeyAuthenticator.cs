using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Shortener.Core.Domain;
using Shortener.Infrastructure.Options;

namespace Shortener.Infrastructure.Auth;

public interface IApiKeyAuthenticator
{
    OwnerId? Authenticate(string presentedKey);
}

public sealed class ApiKeyAuthenticator(IOptionsMonitor<AuthOptions> options) : IApiKeyAuthenticator
{
    public const string HeaderName = "X-Api-Key";

    public OwnerId? Authenticate(string presentedKey)
    {
        var presented = SHA256.HashData(Encoding.UTF8.GetBytes(presentedKey));
        OwnerId? match = null;
        foreach (var configured in options.CurrentValue.Keys)
        {
            var candidate = HashOf(configured);
            if (candidate is null || !CryptographicOperations.FixedTimeEquals(presented, candidate))
            {
                continue;
            }

            match = OwnerId.FromPersisted(configured.OwnerId);
        }

        return match;
    }

    private static byte[]? HashOf(ApiKeyOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.KeySha256))
        {
            return Hex.FromHex(option.KeySha256.Trim());
        }

        return string.IsNullOrWhiteSpace(option.Key)
            ? null
            : SHA256.HashData(Encoding.UTF8.GetBytes(option.Key));
    }
}
