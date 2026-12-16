using System.Text.RegularExpressions;
using Shortener.Core.Common;

namespace Shortener.Core.Domain;

public readonly partial record struct OwnerId
{
    private OwnerId(string value) => Value = value;

    public string Value { get; }

    public static Result<OwnerId> Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result.Failure<OwnerId>(Error.Validation("owner_required", "An owner id is required."));
        }

        var value = raw.Trim();
        if (!Pattern().IsMatch(value))
        {
            return Result.Failure<OwnerId>(Error.Validation(
                "owner_invalid",
                "An owner id must be 1-64 characters: letters, digits, '.', '_' or '-'."));
        }

        return Result.Success(new OwnerId(value));
    }

    public static OwnerId FromPersisted(string value)
    {
        var created = Create(value);
        if (created.IsFailure)
        {
            throw new InvalidOperationException("A persisted owner id is invalid.");
        }

        return created.Value;
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
