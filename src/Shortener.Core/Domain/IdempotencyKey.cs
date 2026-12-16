using Shortener.Core.Common;

namespace Shortener.Core.Domain;

public readonly record struct IdempotencyKey
{
    private IdempotencyKey(string value) => Value = value;

    public string Value { get; }

    public static Result<IdempotencyKey> Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result.Failure<IdempotencyKey>(Error.Validation(
                "idempotency_key_invalid",
                "Idempotency-Key must be 8-128 printable ASCII characters."));
        }

        var value = raw.Trim();
        if (value.Length is < 8 or > 128 || value.Any(static c => c is < (char)0x21 or > (char)0x7e))
        {
            return Result.Failure<IdempotencyKey>(Error.Validation(
                "idempotency_key_invalid",
                "Idempotency-Key must be 8-128 printable ASCII characters."));
        }

        return Result.Success(new IdempotencyKey(value));
    }
}
