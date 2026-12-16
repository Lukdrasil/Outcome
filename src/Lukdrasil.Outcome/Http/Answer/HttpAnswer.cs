using System.Runtime.CompilerServices;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome;

// What a result does as an IResult. The error mapping is looked up when the response is written, because only then is the
// endpoint, and so its group, known.
internal static partial class HttpAnswer
{
    // Marks the request while the answer of a handler is written.
    private static readonly object _answeredByHandler = new();

    // One per application, as each has its own factory.
    private static readonly ConditionalWeakTable<ILoggerFactory, ILogger> _loggers = [];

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
        // A handler may answer with another error or result, which comes back here. That one gets its problem: asking the handlers again
        // could go on forever.
        switch (ErrorAnswer.Decide(error, httpContext, askHandlers: !httpContext.Items.ContainsKey(_answeredByHandler)))
        {
            case ErrorAnswer.Handled handled:
                if (handled.LogLevel is { } level)
                {
                    LogHandled(Logger(httpContext), level, error.Code, error);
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

                break;
            case ErrorAnswer.Problem problem:
                LogAnswer(Logger(httpContext), problem.LogLevel, problem.Status, error.Code, error);
                await TypedResults.Problem(problem.Body).ExecuteAsync(httpContext).ConfigureAwait(false);
                break;
        }
    }

    private static ILogger Logger(HttpContext httpContext) => _loggers.GetValue(
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>(), static factory => factory.CreateLogger("Lukdrasil.Outcome"));

    [LoggerMessage(Message = "Answered {StatusCode} for error {ErrorCode}: {Error}")]
    private static partial void LogAnswer(ILogger logger, LogLevel level, int statusCode, string errorCode, Error error);

    [LoggerMessage(Message = "A handler answered error {ErrorCode}: {Error}")]
    private static partial void LogHandled(ILogger logger, LogLevel level, string errorCode, Error error);
}
