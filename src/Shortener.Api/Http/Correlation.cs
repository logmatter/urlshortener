using System.Text.RegularExpressions;

namespace Shortener.Api.Http;

public static partial class Correlation
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "shortener.correlation";

    public static string Get(HttpContext http) => http.Items[ItemKey] as string ?? "";

    public static bool IsAcceptable(string? value) =>
        !string.IsNullOrEmpty(value) && Pattern().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

public sealed class CorrelationMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[Correlation.HeaderName].ToString();
        var id = Correlation.IsAcceptable(incoming) ? incoming : Guid.NewGuid().ToString("n");
        context.Items[Correlation.ItemKey] = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[Correlation.HeaderName] = id;
            return Task.CompletedTask;
        });
        return next(context);
    }
}
