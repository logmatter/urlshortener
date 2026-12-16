using Shortener.Core.Common;
using Shortener.Core.Domain;

namespace Shortener.Core.Safety;

public interface IUrlSafetyRule
{
    Result Evaluate(TargetUrl url);
}

public interface IUrlSafetyValidator
{
    Result Validate(TargetUrl url);
}

public sealed class UrlSafetyValidator(IEnumerable<IUrlSafetyRule> rules) : IUrlSafetyValidator
{
    private readonly IUrlSafetyRule[] _rules = rules.ToArray();

    public Result Validate(TargetUrl url)
    {
        foreach (var rule in _rules)
        {
            var result = rule.Evaluate(url);
            if (result.IsFailure)
            {
                return result;
            }
        }

        return Result.Success();
    }
}
