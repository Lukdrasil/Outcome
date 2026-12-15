using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Results;

// Resolved when it executes, not when it is created: only then is the endpoint, and so its group's mapping, known.
internal sealed partial class ErrorHttpResult(object error) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        IReadOnlyList<ResultMappingOptions> mappings =
            httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ResultMappingOptions>() ?? [];

        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].TryHandle(error, httpContext, out IResult? answer))
            {
                return answer.ExecuteAsync(httpContext);
            }
        }

        return error is Error known
            ? DefaultAnswer(known, mappings, httpContext).ExecuteAsync(httpContext)
            : throw new InvalidOperationException(MissingHandler(error.GetType()));
    }

    internal static string MissingHandler(Type errorType) =>
        $"No HTTP mapping for the error type '{errorType}'. Register one: WithResultMapping(o => o.OnError<{errorType.Name}>(...)).";

    private static IResult DefaultAnswer(Error error, IReadOnlyList<ResultMappingOptions> mappings, HttpContext httpContext)
    {
        int status = StatusOf(error.Kind, mappings);
        bool isServerError = status >= StatusCodes.Status500InternalServerError;
        LogAnswer(
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Results"),
            isServerError ? LogLevel.Error : LogLevel.Debug, status, error.Code, error.Description);

        ProblemDetails problem = error is ValidationError validation ? Validation(validation) : new ProblemDetails();
        problem.Status = status;
        problem.Title = string.IsNullOrWhiteSpace(error.Code) ? ReasonPhrases.GetReasonPhrase(status) : error.Code;
        // The description of our own failure may name hosts, paths or tables. It belongs to the log.
        problem.Detail = isServerError ? null : error.Description;
        return TypedResults.Problem(problem);
    }

    private static HttpValidationProblemDetails Validation(ValidationError error)
    {
        HttpValidationProblemDetails problem = new(error.Fields
            .GroupBy(f => f.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Message).ToArray(), StringComparer.Ordinal));

        Dictionary<string, string[]> codes = error.Fields
            .Where(f => f.Code is not null)
            .GroupBy(f => f.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Code!).ToArray(), StringComparer.Ordinal);
        if (codes.Count > 0)
        {
            problem.Extensions["errorCodes"] = codes;
        }

        return problem;
    }

    private static int StatusOf(ErrorKind kind, IReadOnlyList<ResultMappingOptions> mappings)
    {
        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].StatusCodes.TryGetValue(kind, out int status))
            {
                return status;
            }
        }

        return kind switch
        {
            ErrorKind.Invalid => StatusCodes.Status400BadRequest,
            ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Conflict => StatusCodes.Status409Conflict,
            ErrorKind.Unprocessable => StatusCodes.Status422UnprocessableEntity,
            ErrorKind.TooManyRequests => StatusCodes.Status429TooManyRequests,
            ErrorKind.Upstream => StatusCodes.Status502BadGateway,
            ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };
    }

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {ErrorDescription}")]
    private static partial void LogAnswer(
        ILogger logger, LogLevel level, int statusCode, string errorCode, string errorDescription);
}
