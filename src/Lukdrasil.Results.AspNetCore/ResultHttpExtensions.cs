using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Results;

/// <summary>Converts a result by hand, for the places the automatic mapping does not reach: MVC actions, middleware, mixed handlers.</summary>
public static class ResultHttpExtensions
{
    /// <summary>The response for a result: its value (200), nothing (204), the value's own response, or the mapped error.</summary>
    public static IResult ToHttpResult<TResult>(this TResult result) where TResult : struct, IOutcome =>
        result.Accept(HttpResultVisitor.Instance);

    /// <summary>The mapped response for an error.</summary>
    public static IResult ToHttpResult(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new ErrorHttpResult(error);
    }

    internal static IResult ToHttpResult(IOutcome outcome) => outcome.Accept(HttpResultVisitor.Instance);

    private sealed class HttpResultVisitor : IOutcomeVisitor<IResult>
    {
        public static readonly HttpResultVisitor Instance = new();

        public IResult Success<T>(T value) => value switch
        {
            Unit => TypedResults.NoContent(),
            IResult result => result,
            _ => TypedResults.Ok(value),
        };

        public IResult Failure<TError>(TError error) where TError : notnull => new ErrorHttpResult(error);
    }
}
