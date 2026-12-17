using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome;

// How an error is answered at an endpoint, decided before anything is written.
internal closed record ErrorAnswer
{
    public static ErrorAnswer Decide(Error error, HttpContext httpContext, Func<HttpContext, bool> mayAskHandlers)
    {
        AnsweredError answered = new(error);
        ErrorMapping mapping = ErrorMapping.Of(httpContext);
        // What the client does not learn from the response must be in the log of a production application. Our own failure is an error
        // there, whatever answered it.
        (ErrorMapping.Ordered Original, ErrorMapping.Ordered Public) rules = mapping.RulesOf(answered);
        int originalStatus = rules.Original.Status;
        LogLevel? untold = ProblemResponse.IsSecret(originalStatus) ? LogLevel.Error
            : answered.IsHidden ? LogLevel.Information
            : null;
        if (mapping.HasHandlers(answered, rules) && mayAskHandlers(httpContext) && mapping.Handle(answered, rules, httpContext) is { } response)
        {
            return new Handled(response, untold, mapping.Services(httpContext.RequestServices));
        }

        int status = answered.IsHidden ? mapping.StatusOf(answered, rules) : originalStatus;
        ProblemDetails body = ProblemResponse.Create(answered, status, mapping, rules);
        return new Problem(
            status, body, ProblemResponse.IsSecret(status) ? LogLevel.Error : untold ?? LogLevel.Debug, mapping.Services(httpContext.RequestServices));
    }

    /// <summary>A handler answered. <paramref name="LogLevel"/>: null when the error is a 4xx that hides nothing, so there is nothing to log.</summary>
    public sealed record Handled(IResult Response, LogLevel? LogLevel, AnswerServices Services) : ErrorAnswer;

    public sealed record Problem(int Status, ProblemDetails Body, LogLevel LogLevel, AnswerServices Services) : ErrorAnswer;
}
