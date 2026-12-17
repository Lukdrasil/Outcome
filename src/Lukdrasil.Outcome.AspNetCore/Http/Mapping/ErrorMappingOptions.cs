using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Lukdrasil.Outcome;

/// <summary>
/// How errors are answered: for the whole application through <c>services.Configure&lt;ErrorMappingOptions&gt;(...)</c>, for a group or
/// an endpoint through <see cref="ErrorMappingExtensions.WithErrorMapping"/>. The closest level wins.
/// </summary>
public sealed class ErrorMappingOptions
{
    // In the order of the calls. Which one wins is decided by ErrorMapping.
    internal List<Rule<int>> Statuses { get; } = [];

    internal List<Rule<Func<Error, HttpContext, IResult?>>> Handlers { get; } = [];

    internal List<Rule<Action<Error, ProblemDetails>>> ProblemChanges { get; } = [];

    /// <summary>
    /// Answers errors of type <typeparamref name="TError"/>, and types derived from it, with this status code, 400 to 599.
    /// On one level the most derived type wins.
    /// </summary>
    public ErrorMappingOptions MapStatus<TError>(int statusCode) where TError : Error
    {
        Statuses.Add(new(typeof(TError), ErrorStatusAttribute.Checked(statusCode)));
        return this;
    }

    /// <summary>
    /// Changes the default problem response of errors of type <typeparamref name="TError"/>, and types derived from it: adds data to
    /// <see cref="ProblemDetails.Extensions"/>, or sets another title. The most derived type has the last word. The status cannot be changed
    /// here, because OpenAPI would not know: use <see cref="MapStatus"/>.
    /// </summary>
    public ErrorMappingOptions CustomizeProblem<TError>(Action<TError, ProblemDetails> change) where TError : Error
    {
        ArgumentNullException.ThrowIfNull(change);
        ProblemChanges.Add(new(typeof(TError), (error, problem) => change((TError)error, problem)));
        return this;
    }

    /// <summary>
    /// Answers errors of type <typeparamref name="TError"/>, and types derived from it, with your own response. The most derived type
    /// is asked first, and of two handlers for one type the last one. Return <see langword="null"/> to leave the error to the next handler,
    /// then to the parent level and finally to the default problem response. To only change that one, use <see cref="CustomizeProblem"/>.
    /// Return an <see cref="Error"/> to answer with that one instead; it gets its problem response and no handler is asked about it.
    /// </summary>
    public ErrorMappingOptions OnError<TError>(Func<TError, HttpContext, IResult?> handler) where TError : Error
    {
        ArgumentNullException.ThrowIfNull(handler);
        Handlers.Add(new(typeof(TError), (error, httpContext) => handler((TError)error, httpContext)));
        return this;
    }

    /// <inheritdoc cref="OnError{TError}(Func{TError, HttpContext, IResult})"/>
    public ErrorMappingOptions OnError<TError>(Func<TError, IResult?> handler) where TError : Error
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnError<TError>((error, _) => handler(error));
    }
}
