using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Shortener.Core.Common;

namespace Shortener.Core.Domain;

public sealed partial class ShortCode : IEquatable<ShortCode>
{
    public const int MinLength = 4;
    public const int MaxLength = 32;

    private static readonly FrozenSet<string> Reserved = new[]
    {
        "api", "health", "healthz", "live", "ready", "metrics", "openapi", "swagger",
        "admin", "static", "assets", "favicon.ico", "robots.txt", "resolve", "links",
        "stats", "docs"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private ShortCode(string value) => Value = value;

    public string Value { get; }

    public static bool IsReserved(string value) => Reserved.Contains(value);

    public static Result<ShortCode> Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result.Failure<ShortCode>(Error.Validation("code_empty", "A short code must not be empty."));
        }

        var candidate = raw.Trim();

        // Reserved words are checked before the shape rule. Several ("api") are shorter than
        // the minimum length, and the caller should hear that the word is banned, not that it
        // should be longer.
        if (Reserved.Contains(candidate))
        {
            return Result.Failure<ShortCode>(Error.Validation(
                "code_reserved",
                $"'{candidate}' is reserved and cannot be used as a short code."));
        }

        if (!Pattern().IsMatch(candidate))
        {
            return Result.Failure<ShortCode>(Error.Validation(
                "code_format_invalid",
                $"A short code must be {MinLength}-{MaxLength} characters: letters, digits, '_' or '-'."));
        }

        return Result.Success(new ShortCode(candidate));
    }

    /// <summary>
    /// Rebuilds a code the service already generated or stored. Re-validating that path would
    /// turn corrupt data into a retry instead of a visible fault.
    /// </summary>
    public static ShortCode FromPersisted(string value) => new(value);

    public bool Equals(ShortCode? other) =>
        other is not null && string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ShortCode other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public override string ToString() => Value;

    [GeneratedRegex("^[A-Za-z0-9_-]{4,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
