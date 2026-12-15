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
            // Null is a success of a Result<string?>: the optional value is absent.
            Unit or null => TypedResults.NoContent(),
            IResult result => result,
            _ => TypedResults.Ok(value),
        };
        return answer.ExecuteAsync(httpContext);
    }

    public static Task WriteErrorAsync(Error error, HttpContext httpContext)
    {
        List<ErrorMappingOptions> mappings =
            Mappings(httpContext.RequestServices, httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ErrorMappingOptions>() ?? []);

        Error shown = error.PublicError;
        // A handler for a whole kind must not see what the error hides; only one for this very type knows about it.
        IResult answer = (ReferenceEquals(shown, error) ? null : Handle(error, exactTypeOnly: true, mappings, httpContext))
            ?? Handle(shown, exactTypeOnly: false, mappings, httpContext)
            ?? DefaultAnswer(shown, error, mappings, httpContext);
        return answer.ExecuteAsync(httpContext);
    }

    /// <summary>Describes the success response to OpenAPI, and says that any other response is a problem.</summary>
    public static void Describe<T>(MethodInfo method, EndpointBuilder endpoint)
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

        // It shows as application/json: ASP.NET would add a content type given here to the success response as well.
        endpoint.Metadata.Add(new ProducesDefaultResponseTypeAttribute(typeof(ProblemDetails)));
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

    private static IResult? Handle(Error error, bool exactTypeOnly, List<ErrorMappingOptions> mappings, HttpContext httpContext)
    {
        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].TryHandle(error, exactTypeOnly, httpContext, out IResult? answer))
            {
                return answer;
            }
        }

        return null;
    }

    private static IResult DefaultAnswer(Error shown, Error original, List<ErrorMappingOptions> mappings, HttpContext httpContext)
    {
        int status = StatusOf(shown.GetType(), mappings);
        ProblemDetails problem = Problem(shown, status, mappings);
        if (!IsServerError(status) && problem.Status is { } changed && IsServerError(changed))
        {
            // The change made it our own failure. Start again, so that nothing written for a client error stays in.
            problem = Problem(shown, changed, mappings);
        }

        status = problem.Status ?? status;
        // What the client does not learn from the response must be in the log of a production application.
        LogLevel level = IsServerError(status) ? LogLevel.Error : ReferenceEquals(shown, original) ? LogLevel.Debug : LogLevel.Information;
        LogAnswer(
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Outcome"),
            level, status, original.Code, original);
        return TypedResults.Problem(problem);
    }

    private static ProblemDetails Problem(Error error, int status, List<ErrorMappingOptions> mappings)
    {
        // What we say about our own failure may name hosts, paths or tables. It belongs to the log.
        bool isPublic = !IsServerError(status);
        ProblemDetails problem = isPublic && error is InvalidError { Fields.Count: > 0 } invalid ? Validation(invalid) : new ProblemDetails();
        problem.Status = status;
        problem.Title = string.IsNullOrWhiteSpace(error.Code) ? ReasonPhrases.GetReasonPhrase(status) : error.Code;
        if (isPublic)
        {
            problem.Detail = error.Description;
            foreach ((string name, object? value) in error.Details)
            {
                problem.Extensions[name] = value;
            }

            error.WriteTo(problem);
        }

        mappings.ForEach(m => m.Customize(error, problem));
        return problem;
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
        // A type that states its status is weaker than a mapping of the type itself and stronger than a mapping of its kind.
        Type stating = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = stating.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && stating != typeof(Error))
        {
            stating = stating.BaseType!;
        }

        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].StatusOf(errorType, stating) is { } status)
            {
                return status;
            }
        }

        return stated?.StatusCode ?? ErrorMappingOptions.Default.StatusOf(errorType, typeof(Error))!.Value;
    }

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {Error}")]
    private static partial void LogAnswer(ILogger logger, LogLevel level, int statusCode, string errorCode, Error error);
}
