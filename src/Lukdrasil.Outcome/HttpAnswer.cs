using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome;

// What a result does as an IResult. The error mapping is looked up when the response is written, because only then is the
// endpoint, and so its group, known.
internal static partial class HttpAnswer
{
    // Marks the request while the answer of a handler is written.
    private static readonly object _answeredByHandler = new();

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

    public static async Task WriteErrorAsync(Error error, HttpContext httpContext)
    {
        AnsweredError answered = new(error);
        ErrorMapping mapping = ErrorMapping.Of(httpContext);

        // A handler may answer with another error or result, which comes back here. That one gets its problem: asking the handlers again
        // could go on forever.
        if (!httpContext.Items.ContainsKey(_answeredByHandler) && mapping.Handle(answered, httpContext) is { } answer)
        {
            if (answered.IsHidden)
            {
                LogHidden(Logger(httpContext), error.Code, error);
            }

            httpContext.Items[_answeredByHandler] = null;
            try
            {
                await answer.ExecuteAsync(httpContext).ConfigureAwait(false);
            }
            finally
            {
                httpContext.Items.Remove(_answeredByHandler);
            }

            return;
        }

        int status = mapping.StatusOf(answered);
        ProblemDetails problem = ProblemResponse.Create(answered, status, mapping);
        // What the client does not learn from the response must be in the log of a production application.
        LogLevel level = ProblemResponse.IsSecret(status) ? LogLevel.Error : answered.IsHidden ? LogLevel.Information : LogLevel.Debug;
        LogAnswer(Logger(httpContext), level, status, error.Code, error);
        await TypedResults.Problem(problem).ExecuteAsync(httpContext).ConfigureAwait(false);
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

        DescribeProblem(endpoint);
    }

    /// <summary>Says to OpenAPI that any response not listed is a problem.</summary>
    // It shows as application/json: ASP.NET would add a content type given here to the success response as well.
    public static void DescribeProblem(EndpointBuilder endpoint) =>
        endpoint.Metadata.Add(new ProducesDefaultResponseTypeAttribute(typeof(ProblemDetails)));

    /// <summary>Announces the status of an error to OpenAPI, after the mapping of the groups and the application is known.</summary>
    public static void DescribeError(Type errorType, EndpointBuilder endpoint)
    {
        int status = ErrorMapping.Of(endpoint).StatusOf(errorType);
        // Two errors can share a status.
        if (!endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Any(m => m.StatusCode == status))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(status, typeof(ProblemDetails), ["application/problem+json"]));
        }
    }

    private static void Populate<T>(MethodInfo method, EndpointBuilder endpoint) where T : IEndpointMetadataProvider =>
        T.PopulateMetadata(method, endpoint);

    private static ILogger Logger(HttpContext httpContext) =>
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Outcome");

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {Error}")]
    private static partial void LogAnswer(ILogger logger, LogLevel level, int statusCode, string errorCode, Error error);

    [LoggerMessage(LogLevel.Information, "A handler answered the public error of {ErrorCode}: {Error}")]
    private static partial void LogHidden(ILogger logger, string errorCode, Error error);
}
