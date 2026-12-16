using System.Net;
using System.Net.Sockets;
using Shortener.Core.Abstractions;
using Shortener.Core.Common;
using Shortener.Core.Domain;

namespace Shortener.Core.Safety;

/// <summary>
/// Rejects destinations that name infrastructure rather than the public internet.
/// Hostnames are not resolved. A name can point at a public address now and a private one
/// later, so a DNS lookup would be both slow and stale. This service never fetches the
/// target; the caller's browser does. The rule still blocks literals and well-known
/// internal names so a trusted short link cannot be aimed at loopback or cloud metadata.
/// </summary>
public sealed class PrivateNetworkRule(ISecuritySettings settings) : IUrlSafetyRule
{
    private static readonly string[] BlockedNames = ["localhost", "metadata.google.internal"];

    private static readonly string[] BlockedSuffixes = [".localhost", ".local", ".internal", ".localdomain"];

    public Result Evaluate(TargetUrl url)
    {
        if (settings.AllowPrivateNetworkTargets)
        {
            return Result.Success();
        }

        var host = url.Host.Trim().TrimEnd('.');
        if (BlockedNames.Contains(host, StringComparer.OrdinalIgnoreCase)
            || BlockedSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
        {
            return Blocked();
        }

        var literal = host.Trim('[', ']');
        return IPAddress.TryParse(literal, out var address) && IsNonPublic(address)
            ? Blocked()
            : Result.Success();
    }

    private static Result Blocked() => Result.Failure(Error.Validation(
        "url_private_target",
        "The target URL must use a public host. Loopback, private, link-local, and metadata addresses are refused."));

    private static bool IsNonPublic(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.Broadcast))
        {
            return true;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsNonPublicV4(address),
            AddressFamily.InterNetworkV6 => IsNonPublicV6(address),
            _ => true
        };
    }

    private static bool IsNonPublicV4(IPAddress address)
    {
        Span<byte> octets = stackalloc byte[4];
        if (!address.TryWriteBytes(octets, out _))
        {
            return true;
        }

        return octets[0] switch
        {
            0 => true,
            10 => true,
            127 => true,
            169 when octets[1] == 254 => true,
            172 when octets[1] is >= 16 and <= 31 => true,
            192 when octets[1] == 168 => true,
            100 when octets[1] is >= 64 and <= 127 => true,
            >= 224 => true,
            _ => false
        };
    }

    private static bool IsNonPublicV6(IPAddress address)
    {
        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast)
        {
            return true;
        }

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out _))
        {
            return true;
        }

        return (bytes[0] & 0xFE) == 0xFC;
    }
}
