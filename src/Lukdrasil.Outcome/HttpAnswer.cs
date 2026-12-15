using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lukdrasil.Outcome;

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

    /// <summary>Announces the status of an error to OpenAPI, after the mapping of the groups and the application is known.</summary>
    public static void DescribeError(Type errorType, EndpointBuilder endpoint)
    {
        List<ErrorMappingOptions> mappings = Mappings(endpoint.ApplicationServices, endpoint.Metadata.OfType<ErrorMappingOptions>());
        int status = StatusOf(errorType, mappings);
        // Two errors can share a status.
        if (!endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Any(m => m.StatusCode == status))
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
        int status = StatusOf(error.GetType(), mappings);
        ProblemDetails problem = error is InvalidError { Fields.Count: > 0 } invalid ? Validation(invalid) : new ProblemDetails();
        problem.Status = status;
        problem.Title = string.IsNullOrWhiteSpace(error.Code) ? ReasonPhrases.GetReasonPhrase(status) : error.Code;
        // What we say about our own failure may name hosts, paths or tables. It belongs to the log.
        if (!IsServerError(status))
        {
            problem.Detail = error.Description;
            foreach ((string name, object? value) in error.Details)
            {
                problem.Extensions[name] = value;
            }
        }

        mappings.ForEach(m => m.Customize(error, problem));

        status = problem.Status ?? status;
        LogAnswer(
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Outcome"),
            IsServerError(status) ? LogLevel.Error : LogLevel.Debug, status, error.Code, error.Description);
        return TypedResults.Problem(problem);
    }

    private static bool IsServerError(int status) => status >= StatusCodes.Status500InternalServerError;

    private static HttpValidationProblemDetails Validation(InvalidError error)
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

    private static int StatusOf(Type errorType, List<ErrorMappingOptions> mappings)
    {
        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].StatusOf(errorType) is { } status)
            {
                return status;
            }
        }

        return ErrorMappingOptions.Default.StatusOf(errorType)!.Value;
    }

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {ErrorDescription}")]
    private static partial void LogAnswer(
        ILogger logger, LogLevel level, int statusCode, string errorCode, string errorDescription);
}
