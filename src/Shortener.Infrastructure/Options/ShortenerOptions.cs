using Microsoft.Extensions.Options;

namespace Shortener.Infrastructure.Options;

public sealed class ShortenerOptions
{
    public const string SectionName = "Shortener";

    public string BaseUrl { get; set; } = "http://localhost:5088";

    public int CodeLength { get; set; } = 7;

    public int MaxGenerationAttempts { get; set; } = 3;

    public int DefaultPageSize { get; set; } = 20;

    public int MaxPageSize { get; set; } = 100;
}

public sealed class ShortenerOptionsValidator : IValidateOptions<ShortenerOptions>
{
    public ValidateOptionsResult Validate(string? name, ShortenerOptions options)
    {
        var errors = new List<string>();

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            errors.Add("Shortener:BaseUrl must be an absolute http or https URL.");
        }
        else
        {
            if (uri.AbsolutePath is not "/" and not "")
            {
                errors.Add("Shortener:BaseUrl must not include a path. Short codes are served from the site root.");
            }

            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            {
                errors.Add("Shortener:BaseUrl must not include a query or fragment.");
            }
        }

        if (options.CodeLength is < 7 or > 16)
        {
            errors.Add("Shortener:CodeLength must be between 7 and 16.");
        }

        if (options.MaxGenerationAttempts is < 1 or > 10)
        {
            errors.Add("Shortener:MaxGenerationAttempts must be between 1 and 10.");
        }

        if (options.DefaultPageSize < 1)
        {
            errors.Add("Shortener:DefaultPageSize must be at least 1.");
        }

        if (options.MaxPageSize < options.DefaultPageSize || options.MaxPageSize > 500)
        {
            errors.Add("Shortener:MaxPageSize must be between DefaultPageSize and 500.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
