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
        // What the client does not learn from the response must be in the log of a production application. Our own failure is an error
        // there, whatever answered it.
        LogLevel? untold = ProblemResponse.IsSecret(mapping.StatusOf(error.GetType())) ? LogLevel.Error
            : answered.IsHidden ? LogLevel.Information
            : null;
        if (askHandlers && mapping.Handle(answered, httpContext) is { } response)
        {
            return new Handled(response, untold);
        }

        int status = mapping.StatusOf(answered);
        ProblemDetails body = ProblemResponse.Create(answered, status, mapping);
        return new Problem(status, body, ProblemResponse.IsSecret(status) ? LogLevel.Error : untold ?? LogLevel.Debug);
    }

    /// <summary>A handler answered. <paramref name="LogLevel"/>: null when the error is a 4xx that hides nothing, so there is nothing to log.</summary>
    public sealed record Handled(IResult Response, LogLevel? LogLevel) : ErrorAnswer;

    public sealed record Problem(int Status, ProblemDetails Body, LogLevel LogLevel) : ErrorAnswer;
}
