using System.Security.Cryptography;
using Shortener.Core.Abstractions;
using Shortener.Core.Domain;

namespace Shortener.Infrastructure.Codes;

public sealed class RandomBase62Generator(IShortenerSettings settings) : IShortCodeGenerator
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    public ShortCode Next()
    {
        var length = Math.Clamp(settings.CodeLength, 7, 16);
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return ShortCode.FromPersisted(new string(chars));
    }
}
