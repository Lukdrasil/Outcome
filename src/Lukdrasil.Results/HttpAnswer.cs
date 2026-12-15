using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lukdrasil.Results;

// What a result does as an IResult. The error mapping is looked up when the response is written, because only then is the
// endpoint, and so its group, known.
internal static partial class HttpAnswer
{
    private static readonly MethodInfo _populate =
        typeof(HttpAnswer).GetMethod(nameof(Populate), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static Task WriteValueAsync<T>(T value, HttpContext httpContext)
    {
        IResult answer = value switch
        {
            Unit => TypedResults.NoContent(),
            IResult result => result,
            _ => TypedResults.Ok(value),
        };
        return answer.ExecuteAsync(httpContext);
    }

    public static Task WriteErrorAsync(object error, HttpContext httpContext)
    {
        List<ErrorMappingOptions> mappings =
            Mappings(httpContext.RequestServices, httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ErrorMappingOptions>() ?? []);

        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].TryHandle(error, httpContext, out IResult? answer))
            {
                return answer.ExecuteAsync(httpContext);
            }
        }

        return error is Error known
            ? DefaultAnswer(known, mappings, httpContext).ExecuteAsync(httpContext)
            : throw MissingHandler(error.GetType());
    }

    /// <summary>Describes the success response to OpenAPI, and rejects an error type that nothing can answer.</summary>
    public static void Describe<T, TError>(MethodInfo method, EndpointBuilder endpoint)
    {
        if (typeof(T) == typeof(Unit))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status204NoContent, typeof(void)));
        }
        else if (typeof(IEndpointMetadataProvider).IsAssignableFrom(typeof(T)) && !typeof(T).IsInterface)
        {
            _populate.MakeGenericMethod(typeof(T)).Invoke(null, [method, endpoint]);
        }
        else if (!typeof(IResult).IsAssignableFrom(typeof(T)))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(T), ["application/json"]));
        }

        if (!typeof(Error).IsAssignableFrom(typeof(TError)))
        {
            // The groups add their metadata after this method. A filter factory runs once they have, still before any request.
            endpoint.FilterFactories.Add((_, next) =>
                Mappings(endpoint.ApplicationServices, endpoint.Metadata.OfType<ErrorMappingOptions>()).Exists(o => o.Handles(typeof(TError)))
                    ? next
                    : throw MissingHandler(typeof(TError)));
        }
    }

    /// <summary>The error statuses an endpoint announces, after the status codes of its groups and the application are applied.</summary>
    public static void DescribeErrors(ErrorKind[] kinds, EndpointBuilder endpoint)
    {
        List<ErrorMappingOptions> mappings = Mappings(endpoint.ApplicationServices, endpoint.Metadata.OfType<ErrorMappingOptions>());
        foreach (int status in kinds.Select(kind => StatusOf(kind, mappings)).Distinct())
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(status, typeof(ProblemDetails), ["application/problem+json"]));
        }
    }

    // From the application to the endpoint: the last one is the closest.
    private static List<ErrorMappingOptions> Mappings(IServiceProvider services, IEnumerable<ErrorMappingOptions> endpointMappings) =>
        services.GetService<IOptions<ErrorMappingOptions>>() is { } application
            ? [application.Value, .. endpointMappings]
            : [.. endpointMappings];

    private static void Populate<T>(MethodInfo method, EndpointBuilder endpoint) where T : IEndpointMetadataProvider =>
        T.PopulateMetadata(method, endpoint);

    private static InvalidOperationException MissingHandler(Type errorType) => new(
        $"No HTTP mapping for the error type '{errorType}'. Register one on the endpoint or its group: "
        + $"WithErrorMapping(o => o.OnError<{errorType.Name}>(...)).");

    private static IResult DefaultAnswer(Error error, List<ErrorMappingOptions> mappings, HttpContext httpContext)
    {
        int status = StatusOf(error.Kind, mappings);
        ProblemDetails problem = error is ValidationError validation ? Validation(validation) : new ProblemDetails();
        problem.Status = status;
        problem.Title = string.IsNullOrWhiteSpace(error.Code) ? ReasonPhrases.GetReasonPhrase(status) : error.Code;
        // The description of our own failure may name hosts, paths or tables. It belongs to the log.
        problem.Detail = IsServerError(status) ? null : error.Description;
        mappings.ForEach(m => m.Customize(error, problem));

        status = problem.Status ?? status;
        LogAnswer(
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Results"),
            IsServerError(status) ? LogLevel.Error : LogLevel.Debug, status, error.Code, error.Description);
        return TypedResults.Problem(problem);
    }

    private static bool IsServerError(int status) => status >= StatusCodes.Status500InternalServerError;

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

    private static int StatusOf(ErrorKind kind, List<ErrorMappingOptions> mappings)
    {
        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].TryGetStatus(kind, out int status))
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
