using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Lukdrasil.Outcome;

// What a result does as an IResult. The error mapping is looked up when the response is written, because only then is the
// endpoint, and so its group, known.
internal static partial class HttpAnswer
{
    // Marks the request while the answer of a handler is written.
    private static readonly object _answeredByHandler = new();

    public static Task WriteValueAsync<T>(T value, HttpContext httpContext) => value switch
    {
        // Null is a success of a Result<string?>: the optional value is absent.
        Unit or null => TypedResults.NoContent().ExecuteAsync(httpContext),
        IResult result => result.ExecuteAsync(httpContext),
        _ => WriteJsonAsync(value, httpContext),
    };

    /// <summary>Writes a value the endpoint filter got as an object. <paramref name="declared"/>: of the declared type of the value; null
    /// when that is <see cref="Unit"/> or an <see cref="IResult"/>.</summary>
    public static Task WriteValueAsync(object? value, JsonTypeInfo? declared, HttpContext httpContext) => value switch
    {
        Unit or null => TypedResults.NoContent().ExecuteAsync(httpContext),
        IResult result => result.ExecuteAsync(httpContext),
        _ => WriteJsonAsync(value, declared!, httpContext),
    };

    // As Ok<T> writes the value, without its two log lines.
    private static Task WriteJsonAsync<T>(T value, HttpContext httpContext)
    {
        if (httpContext.RequestServices.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions is not { } options)
        {
            return TypedResults.Ok(value).ExecuteAsync(httpContext);
        }

        HttpResponse response = httpContext.Response;
        response.StatusCode = StatusCodes.Status200OK;
        JsonTypeInfo<T> type = Metadata<T>.Of(options);
        return WritesAsObject(type, value!)
            ? response.WriteAsJsonAsync<object>(value!, Metadata<object>.Of(options))
            : response.WriteAsJsonAsync(value, type);
    }

    private static Task WriteJsonAsync(object value, JsonTypeInfo declared, HttpContext httpContext)
    {
        HttpResponse response = httpContext.Response;
        response.StatusCode = StatusCodes.Status200OK;
        return WritesAsObject(declared, value)
            ? response.WriteAsJsonAsync<object>(value, Metadata<object>.Of(declared.Options))
            : response.WriteAsJsonAsync(value, declared);
    }

    // The declared type decides, unless the value is of another type and the declared one says nothing about its derived types. Then
    // the value is written as object, which ASP.NET does to stay clear of source generators.
    private static bool WritesAsObject(JsonTypeInfo declared, object value) =>
        !declared.Type.IsValueType && !declared.Type.IsSealed && value.GetType() != declared.Type && declared.PolymorphismOptions is null;

    // Looking the metadata up costs more than writing a small value, so it is kept for each settings.
    private static class Metadata<T>
    {
        private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonTypeInfo<T>> _ofOptions = [];

        public static JsonTypeInfo<T> Of(JsonSerializerOptions options) =>
            _ofOptions.GetValue(options, static options => options.GetTypeInfo<T>());
    }

    // A handler may answer with another error or result, which comes back here. That one gets its problem: asking the handlers again
    // could go on forever.
    public static Task WriteErrorAsync(Error error, HttpContext httpContext) =>
        ErrorAnswer.Decide(error, httpContext, static httpContext => !httpContext.Items.ContainsKey(_answeredByHandler)) switch
        {
            ErrorAnswer.Handled handled => WriteHandledAsync(handled, error, httpContext),
            ErrorAnswer.Problem problem => WriteProblemAsync(problem, error, httpContext),
        };

    private static async Task WriteHandledAsync(ErrorAnswer.Handled handled, Error error, HttpContext httpContext)
    {
        if (handled.LogLevel is { } level)
        {
            LogHandled(handled.Services.Logger ?? Logger(httpContext), level, error.Code, error);
        }

        httpContext.Items[_answeredByHandler] = null;
        try
        {
            await handled.Response.ExecuteAsync(httpContext).ConfigureAwait(false);
        }
        finally
        {
            httpContext.Items.Remove(_answeredByHandler);
        }
    }

    private static Task WriteProblemAsync(ErrorAnswer.Problem problem, Error error, HttpContext httpContext)
    {
        LogAnswer(problem.Services.Logger ?? Logger(httpContext), problem.LogLevel, problem.Status, error.Code, error);
        return ProblemWriter.WriteAsync(httpContext, problem.Body, problem.Status, problem.Services.Problems);
    }

    // Without logging: fails as asking for it fails.
    private static ILogger Logger(HttpContext httpContext) => httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lukdrasil.Outcome");

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {Error}")]
    private static partial void LogAnswer(ILogger logger, LogLevel level, int statusCode, string errorCode, Error error);

    [LoggerMessage(Message = "A handler answered error {ErrorCode}: {Error}")]
    private static partial void LogHandled(ILogger logger, LogLevel level, string errorCode, Error error);
}
