using Shortener.Core.Abstractions;
using Shortener.Core.Common;
using Shortener.Core.Domain;

namespace Shortener.Core.Safety;

public sealed class DeniedHostRule(ISecuritySettings settings) : IUrlSafetyRule
{
    public Result Evaluate(TargetUrl url)
    {
        var host = url.Host.Trim().TrimEnd('.');
        foreach (var denied in settings.DeniedHosts)
        {
            var candidate = denied.Trim().TrimStart('*').TrimStart('.').TrimEnd('.');
            if (candidate.Length == 0)
            {
                continue;
            }

            if (host.Equals(candidate, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + candidate, StringComparison.OrdinalIgnoreCase))
            {
                return Result.Failure(Error.Validation(
                    "url_denied_host",
                    $"The host '{host}' is blocked by policy."));
            }
        }

        return Result.Success();
    }
}
