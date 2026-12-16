using Shortener.Api.Http;
using Shortener.Core.Domain;
using Shortener.Infrastructure.Auth;

namespace Shortener.Api.Auth;

public static class OwnerContext
{
    public const string ItemKey = "shortener.owner";

    public static OwnerId Get(HttpContext http) =>
        http.Items[ItemKey] is OwnerId owner
            ? owner
            : throw new InvalidOperationException("The request has no authenticated owner.");
}

public sealed class ApiKeyFilter(IApiKeyAuthenticator authenticator) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!http.Request.Headers.TryGetValue(ApiKeyAuthenticator.HeaderName, out var values)
            || values.Count != 1
            || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return Unauthorized(http);
        }

        var owner = authenticator.Authenticate(values.ToString());
        if (owner is null)
        {
            return Unauthorized(http);
        }

        http.Items[OwnerContext.ItemKey] = owner.Value;
        return await next(context);
    }

    private static IResult Unauthorized(HttpContext http) =>
        Results.Problem(
            title: "Unauthorized",
            detail: "A valid API key is required.",
            statusCode: StatusCodes.Status401Unauthorized,
            extensions: ProblemResults.Extensions(http, "unauthorized"));
}
