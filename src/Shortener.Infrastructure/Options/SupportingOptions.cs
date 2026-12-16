using System.Globalization;
using Microsoft.Extensions.Options;

namespace Shortener.Infrastructure.Options;

public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    public int LinkTtlSeconds { get; set; } = 300;

    public int MissingTtlSeconds { get; set; } = 30;

    public int MaxEntries { get; set; } = 10_000;
}

public sealed class CacheOptionsValidator : IValidateOptions<CacheOptions>
{
    public ValidateOptionsResult Validate(string? name, CacheOptions options)
    {
        var errors = new List<string>();
        if (options.LinkTtlSeconds is < 1 or > 86_400)
        {
            errors.Add("Cache:LinkTtlSeconds must be between 1 and 86400.");
        }

        if (options.MissingTtlSeconds is < 1 or > 600)
        {
            errors.Add("Cache:MissingTtlSeconds must be between 1 and 600.");
        }

        if (options.MissingTtlSeconds > options.LinkTtlSeconds)
        {
            errors.Add("Cache:MissingTtlSeconds must not exceed LinkTtlSeconds.");
        }

        if (options.MaxEntries is < 100 or > 1_000_000)
        {
            errors.Add("Cache:MaxEntries must be between 100 and 1000000.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

public sealed class AnalyticsOptions
{
    public const string SectionName = "Analytics";

    public int QueueCapacity { get; set; } = 10_000;

    public int BatchSize { get; set; } = 200;

    public int WriteTimeoutSeconds { get; set; } = 5;

    public int ShutdownDrainSeconds { get; set; } = 5;

    public int DegradedQueueDepth { get; set; } = 8_000;
}

public sealed class AnalyticsOptionsValidator : IValidateOptions<AnalyticsOptions>
{
    public ValidateOptionsResult Validate(string? name, AnalyticsOptions options)
    {
        var errors = new List<string>();
        if (options.QueueCapacity is < 100 or > 1_000_000)
        {
            errors.Add("Analytics:QueueCapacity must be between 100 and 1000000.");
        }

        if (options.BatchSize is < 1 or > 1_000)
        {
            errors.Add("Analytics:BatchSize must be between 1 and 1000.");
        }

        if (options.WriteTimeoutSeconds is < 1 or > 60)
        {
            errors.Add("Analytics:WriteTimeoutSeconds must be between 1 and 60.");
        }

        if (options.ShutdownDrainSeconds is < 1 or > 30)
        {
            errors.Add("Analytics:ShutdownDrainSeconds must be between 1 and 30.");
        }

        if (options.DegradedQueueDepth < 1 || options.DegradedQueueDepth >= options.QueueCapacity)
        {
            errors.Add("Analytics:DegradedQueueDepth must be at least 1 and less than QueueCapacity.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    public bool AllowPrivateNetworkTargets { get; set; }

    public string[] DeniedHosts { get; set; } = [];
}

public sealed class SecurityOptionsValidator : IValidateOptions<SecurityOptions>
{
    public ValidateOptionsResult Validate(string? name, SecurityOptions options)
    {
        var errors = new List<string>();
        foreach (var host in options.DeniedHosts)
        {
            var candidate = host.Trim().TrimStart('*').TrimStart('.').TrimEnd('.');
            if (candidate.Length is 0 or > 253
                || candidate.Any(ch => char.IsWhiteSpace(ch) || ch is '/' or '\\' or ':' or '@'))
            {
                errors.Add($"Security:DeniedHosts contains an invalid host '{host}'.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

public sealed class ApiKeyOption
{
    public string Name { get; set; } = "";

    public string OwnerId { get; set; } = "";

    public string? Key { get; set; }

    public string? KeySha256 { get; set; }
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public List<ApiKeyOption> Keys { get; set; } = [];
}

public sealed class AuthOptionsValidator : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        if (options.Keys.Count == 0)
        {
            return ValidateOptionsResult.Fail(
                "Auth:Keys must contain at least one API key. The service refuses to start without one.");
        }

        var errors = new List<string>();
        var owners = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < options.Keys.Count; index++)
        {
            var key = options.Keys[index];
            var prefix = $"Auth:Keys:{index}";
            if (string.IsNullOrWhiteSpace(key.Name) || key.Name.Length > 64)
            {
                errors.Add($"{prefix}:Name is required and must be at most 64 characters.");
            }

            if (key.OwnerId.Length is < 1 or > 64 || key.OwnerId.Any(ch => !IsOwnerChar(ch)))
            {
                errors.Add($"{prefix}:OwnerId must be 1-64 characters of letters, digits, '.', '_' or '-'.");
            }
            else if (!owners.Add(key.OwnerId))
            {
                errors.Add($"{prefix}:OwnerId '{key.OwnerId}' is duplicated. Each owner has one key in this prototype.");
            }

            var hasKey = !string.IsNullOrWhiteSpace(key.Key);
            var hasHash = !string.IsNullOrWhiteSpace(key.KeySha256);
            if (hasKey == hasHash)
            {
                errors.Add($"{prefix} must set exactly one of Key or KeySha256.");
                continue;
            }

            if (hasKey && key.Key!.Trim().Length < 16)
            {
                errors.Add($"{prefix}:Key must be at least 16 characters.");
            }

            if (hasHash && !IsSha256(key.KeySha256!))
            {
                errors.Add($"{prefix}:KeySha256 must be 64 hexadecimal characters.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static bool IsOwnerChar(char ch) => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-';

    private static bool IsSha256(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        return trimmed.All(static ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
    }
}

public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimit";

    public int WritesPerMinute { get; set; } = 30;

    public int ReadsPerMinute { get; set; } = 120;

    public int ResolvesPerMinute { get; set; } = 600;
}

public sealed class RateLimitOptionsValidator : IValidateOptions<RateLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitOptions options)
    {
        var errors = new List<string>();
        if (options.WritesPerMinute is < 1 or > 100_000)
        {
            errors.Add("RateLimit:WritesPerMinute must be between 1 and 100000.");
        }

        if (options.ReadsPerMinute is < 1 or > 100_000)
        {
            errors.Add("RateLimit:ReadsPerMinute must be between 1 and 100000.");
        }

        if (options.ResolvesPerMinute is < 1 or > 100_000)
        {
            errors.Add("RateLimit:ResolvesPerMinute must be between 1 and 100000.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

internal static class Hex
{
    public static byte[] FromHex(string value)
    {
        var bytes = new byte[value.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = byte.Parse(value.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return bytes;
    }
}
