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
    /// <summary>The member of a validation problem with the codes of the fields.</summary>
    internal const string ErrorCodes = "errorCodes";

    private const int MaxPublicErrors = 16;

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

        List<Error> errors = WithPublicErrors(error);
        IResult answer = Handle(errors, mappings, httpContext) ?? DefaultAnswer(errors, mappings, httpContext);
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

    // The error, its public error, the public error of that one and so on. The client sees the last one.
    private static List<Error> WithPublicErrors(Error error)
    {
        List<Error> errors = [error];
        while (errors[^1].PublicError is { } next && !next.Equals(errors[^1]))
        {
            errors.Add(errors.Count < MaxPublicErrors
                ? next
                : throw new InvalidOperationException($"The {nameof(Error.PublicError)} of {error.GetType()} never ends."));
        }

        return errors;
    }

    private static IResult? Handle(List<Error> errors, List<ErrorMappingOptions> mappings, HttpContext httpContext)
    {
        // A handler for a whole kind must not see what an error hides; only one for that very type knows about it.
        foreach (Error error in errors)
        {
            if (Handle(error, exactType: true, mappings, httpContext) is { } exact)
            {
                return Answered(error, exact);
            }
        }

        return Handle(errors[^1], exactType: false, mappings, httpContext) is { } general ? Answered(errors[^1], general) : null;

        IResult Answered(Error handled, IResult answer)
        {
            if (!ReferenceEquals(handled, errors[0]))
            {
                // The handler did not see the original, so nobody else can log it.
                LogHidden(Logger(httpContext), errors[0].Code, errors[0]);
            }

            return answer;
        }
    }

    private static IResult? Handle(Error error, bool exactType, List<ErrorMappingOptions> mappings, HttpContext httpContext)
    {
        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].TryHandle(error, exactType, httpContext, out IResult? answer))
            {
                return answer;
            }
        }

        return null;
    }

    private static IResult DefaultAnswer(List<Error> errors, List<ErrorMappingOptions> mappings, HttpContext httpContext)
    {
        Error original = errors[0];
        int status = errors.Select(e => MappedStatusOf(e.GetType(), e.GetType(), mappings)).FirstOrDefault(s => s is not null)
            ?? StatusOf(errors[^1].GetType(), mappings);
        ProblemDetails problem = Problem(errors, status, mappings);
        if (!IsServerError(status) && problem.Status is { } changed && IsServerError(changed))
        {
            // The change made it our own failure. Start again, so that nothing written for a client error stays in.
            problem = Problem(errors, changed, mappings);
        }

        status = problem.Status ?? status;
        // What the client does not learn from the response must be in the log of a production application.
        LogLevel level = IsServerError(status) ? LogLevel.Error : errors.Count == 1 ? LogLevel.Debug : LogLevel.Information;
        LogAnswer(Logger(httpContext), level, status, original.Code, original);
        return TypedResults.Problem(problem);
    }

    private static ProblemDetails Problem(List<Error> errors, int status, List<ErrorMappingOptions> mappings)
    {
        Error error = errors[^1];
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

        mappings.ForEach(m => m.Customize(error, exactTypeOnly: false, problem));
        foreach (Error hidden in errors.SkipLast(1).Reverse())
        {
            mappings.ForEach(m => m.Customize(hidden, exactTypeOnly: true, problem));
        }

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
            problem.Extensions[ErrorCodes] = codes;
        }

        return problem;
    }

    private static int StatusOf(Type errorType, List<ErrorMappingOptions> mappings)
    {
        // The closest type that states its status. A mapping of the types up to it is stronger, a mapping of its kind is weaker.
        Type statedOn = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = statedOn.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && statedOn != typeof(Error))
        {
            statedOn = statedOn.BaseType!;
        }

        return MappedStatusOf(errorType, errorType, mappings)
            ?? MappedStatusOf(errorType, statedOn, mappings)
            ?? stated?.StatusCode
            ?? ErrorMappingOptions.Default.StatusOf(errorType, typeof(Error))!.Value;
    }

    private static int? MappedStatusOf(Type errorType, Type last, List<ErrorMappingOptions> mappings)
    {
        for (int i = mappings.Count - 1; i >= 0; i--)
        {
            if (mappings[i].StatusOf(errorType, last) is { } status)
            {
                return status;
            }
        }

        return null;
    }

    private static ILogger Logger(HttpContext httpContext) =>
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Outcome");

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {Error}")]
    private static partial void LogAnswer(ILogger logger, LogLevel level, int statusCode, string errorCode, Error error);

    [LoggerMessage(LogLevel.Information, "A handler answered the public error of {ErrorCode}: {Error}")]
    private static partial void LogHidden(ILogger logger, string errorCode, Error error);
}
