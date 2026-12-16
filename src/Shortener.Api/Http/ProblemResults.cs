using System.Data.Common;
using Microsoft.AspNetCore.Diagnostics;
using Shortener.Core.Common;

namespace Shortener.Api.Http;

public static class ProblemResults
{
    public static IResult FromError(this Error error, HttpContext http) =>
        Results.Problem(
            title: Title(StatusFor(error.Type)),
            detail: error.Detail,
            statusCode: StatusFor(error.Type),
            extensions: Extensions(http, error.Code));

    public static Dictionary<string, object?> Extensions(HttpContext http, string code) => new()
    {
        ["code"] = code,
        ["correlationId"] = Correlation.Get(http)
    };

    public static (int Status, string Code) MapException(Exception exception)
    {
        return ContainsDependencyFailure(exception)
            ? (StatusCodes.Status503ServiceUnavailable, "dependency_unavailable")
            : (StatusCodes.Status500InternalServerError, "internal_error");
    }

    private static bool ContainsDependencyFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException or TimeoutException)
            {
                return true;
            }
        }

        return false;
    }

    private static int StatusFor(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status422UnprocessableEntity,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Gone => StatusCodes.Status410Gone,
        ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError
    };

    private static string Title(int status) => status switch
    {
        StatusCodes.Status409Conflict => "Conflict",
        StatusCodes.Status404NotFound => "Not found",
        StatusCodes.Status410Gone => "Gone",
        StatusCodes.Status422UnprocessableEntity => "Validation failed",
        StatusCodes.Status503ServiceUnavailable => "Service unavailable",
        _ => "Internal error"
    };
}

public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return true;
        }

        // An unreadable body is a client error. Handling it here turned it into a 500
        // because this handler runs before the host's own 400 response is left in place.
        if (exception is BadHttpRequestException)
        {
            logger.LogInformation("Rejected an unreadable request body.");
            return false;
        }

        var (status, code) = ProblemResults.MapException(exception);
        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Request failed with {Code}", code);
        }
        else
        {
            logger.LogInformation("Rejected request with {Code}: {Message}", code, exception.Message);
        }

        if (httpContext.Response.HasStarted)
        {
            return true;
        }

        var (title, detail) = status switch
        {
            StatusCodes.Status503ServiceUnavailable =>
                ("Service unavailable", "A dependency failed. The request is safe to retry."),
            >= StatusCodes.Status500InternalServerError =>
                ("Internal error", "The request could not be completed."),
            _ => ("Invalid request", "The request could not be read.")
        };

        httpContext.Response.StatusCode = status;
        await Results.Problem(
            title: title,
            detail: detail,
            statusCode: status,
            extensions: ProblemResults.Extensions(httpContext, code)).ExecuteAsync(httpContext);

        return true;
    }
}
