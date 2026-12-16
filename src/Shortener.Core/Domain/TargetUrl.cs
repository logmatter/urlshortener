using Shortener.Core.Common;

namespace Shortener.Core.Domain;

public sealed class TargetUrl
{
    public const int MaxLength = 2048;

    private TargetUrl(string absoluteUri, string host)
    {
        AbsoluteUri = absoluteUri;
        Host = host;
    }

    public string AbsoluteUri { get; }

    public string Host { get; }

    public static Result<TargetUrl> Create(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result.Failure<TargetUrl>(Error.Validation("url_required", "A target URL is required."));
        }

        var candidate = raw.Trim();
        if (candidate.Length > MaxLength)
        {
            return Result.Failure<TargetUrl>(Error.Validation(
                "url_too_long",
                $"A target URL must be at most {MaxLength} characters."));
        }

        if (candidate.Any(char.IsControl))
        {
            return Result.Failure<TargetUrl>(Error.Validation(
                "url_invalid",
                "The target URL contains control characters."));
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return Invalid();
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return Result.Failure<TargetUrl>(Error.Validation(
                "url_scheme",
                "Only http and https URLs can be shortened."));
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return Result.Failure<TargetUrl>(Error.Validation(
                "url_userinfo",
                "The target URL must not embed credentials."));
        }

        if (string.IsNullOrEmpty(uri.IdnHost) || uri.IdnHost == ".")
        {
            return Invalid();
        }

        // AbsoluteUri drops the fragment. A shortened link that loses "#section" is wrong.
        var stored = uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            stored += uri.Fragment;
        }

        if (stored.Length > MaxLength)
        {
            return Result.Failure<TargetUrl>(Error.Validation(
                "url_too_long",
                $"A target URL must be at most {MaxLength} characters."));
        }

        return Result.Success(new TargetUrl(stored, uri.IdnHost));
    }

    private static Result<TargetUrl> Invalid() =>
        Result.Failure<TargetUrl>(Error.Validation(
            "url_invalid",
            "The target URL must be an absolute http or https URL."));
}
