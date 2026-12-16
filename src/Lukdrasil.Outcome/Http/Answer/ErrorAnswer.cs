using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome;

// How an error is answered at an endpoint, decided before anything is written.
internal closed record ErrorAnswer
{
    public static ErrorAnswer Decide(Error error, HttpContext httpContext, bool askHandlers)
    {
        AnsweredError answered = new(error);
        ErrorMapping mapping = ErrorMapping.Of(httpContext);
        if (askHandlers && mapping.Handle(answered, httpContext) is { } response)
        {
            return new Handled(response, answered.IsHidden);
        }

        int status = mapping.StatusOf(answered);
        ProblemDetails body = ProblemResponse.Create(answered, status, problem => mapping.Customize(answered, problem));
        // What the client does not learn from the response must be in the log of a production application.
        LogLevel level = ProblemResponse.IsSecret(status) ? LogLevel.Error : answered.IsHidden ? LogLevel.Information : LogLevel.Debug;
        return new Problem(status, body, level);
    }

    /// <summary>A handler answered. <paramref name="IsHidden"/>: it answered the public error, so the original belongs to the log.</summary>
    public sealed record Handled(IResult Response, bool IsHidden) : ErrorAnswer;

    public sealed record Problem(int Status, ProblemDetails Body, LogLevel LogLevel) : ErrorAnswer;
}
