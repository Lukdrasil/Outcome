using System.Diagnostics.CodeAnalysis;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Lukdrasil.Results;

/// <summary>
/// How errors are answered: for the whole application through <c>services.Configure&lt;ErrorMappingOptions&gt;(...)</c>, for a group or
/// an endpoint through <see cref="ErrorMappingExtensions.WithErrorMapping"/>. The closest level wins.
/// </summary>
public sealed class ErrorMappingOptions
{
    private readonly List<(Type ErrorType, Func<object, HttpContext, IResult?> Handler)> _handlers = [];

    private readonly List<(Type ErrorType, Action<Error, ProblemDetails> Change)> _problemChanges = [];
    private readonly Dictionary<ErrorKind, int> _statuses = [];

    /// <summary>Answers errors of this kind with another status code than the default one.</summary>
    public ErrorMappingOptions MapStatus(ErrorKind kind, int statusCode)
    {
        _statuses[kind] = statusCode;
        return this;
    }

    /// <summary>
    /// Changes the default problem response of errors of type <typeparamref name="TError"/>, and types derived from it: adds data to
    /// <see cref="ProblemDetails.Extensions"/>, or sets another status or title. The most derived type has the last word.
    /// </summary>
    public ErrorMappingOptions CustomizeProblem<TError>(Action<TError, ProblemDetails> change) where TError : Error
    {
        ArgumentNullException.ThrowIfNull(change);
        int position = _problemChanges.FindIndex(c => typeof(TError) != c.ErrorType && typeof(TError).IsAssignableFrom(c.ErrorType));
        _problemChanges.Insert(position < 0 ? _problemChanges.Count : position, (typeof(TError), (error, problem) =>
        {
            if (error is TError typed)
            {
                change(typed, problem);
            }
        }));
        return this;
    }

    /// <summary>
    /// Answers errors of type <typeparamref name="TError"/>, and types derived from it, with your own response. The most derived type
    /// is asked first. Return <see langword="null"/> to leave the error to the next handler, then to the parent level and finally to
    /// the default problem response. To only change that one, use <see cref="CustomizeProblem"/>.
    /// </summary>
    public ErrorMappingOptions OnError<TError>(Func<TError, HttpContext, IResult?> handler) where TError : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);
        int position = _handlers.FindIndex(h => typeof(TError) != h.ErrorType && h.ErrorType.IsAssignableFrom(typeof(TError)));
        _handlers.Insert(
            position < 0 ? _handlers.Count : position,
            (typeof(TError), (error, httpContext) => error is TError typed ? handler(typed, httpContext) : null));
        return this;
    }

    /// <inheritdoc cref="OnError{TError}(Func{TError, HttpContext, IResult})"/>
    public ErrorMappingOptions OnError<TError>(Func<TError, IResult?> handler) where TError : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnError<TError>((error, _) => handler(error));
    }

    internal bool TryGetStatus(ErrorKind kind, out int statusCode) => _statuses.TryGetValue(kind, out statusCode);

    internal void Customize(Error error, ProblemDetails problem)
    {
        foreach ((_, Action<Error, ProblemDetails> change) in _problemChanges)
        {
            change(error, problem);
        }
    }

    internal bool Handles(Type errorType) => _handlers.Exists(h => h.ErrorType.IsAssignableFrom(errorType));

    internal bool TryHandle(object error, HttpContext httpContext, [NotNullWhen(true)] out IResult? answer)
    {
        foreach ((_, Func<object, HttpContext, IResult?> handler) in _handlers)
        {
            if (handler(error, httpContext) is { } result)
            {
                answer = result;
                return true;
            }
        }

        answer = null;
        return false;
    }
}
