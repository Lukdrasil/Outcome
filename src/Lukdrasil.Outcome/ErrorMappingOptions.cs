using System.Diagnostics.CodeAnalysis;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Lukdrasil.Outcome;

/// <summary>
/// How errors are answered: for the whole application through <c>services.Configure&lt;ErrorMappingOptions&gt;(...)</c>, for a group or
/// an endpoint through <see cref="ErrorMappingExtensions.WithErrorMapping"/>. The closest level wins.
/// </summary>
public sealed class ErrorMappingOptions
{
    private readonly List<(Type ErrorType, Func<Error, HttpContext, IResult?> Handler)> _handlers = [];

    private readonly List<(Type ErrorType, Action<Error, ProblemDetails> Change)> _problemChanges = [];
    private readonly Dictionary<Type, int> _statuses = [];

    internal static ErrorMappingOptions Default { get; } = new ErrorMappingOptions()
        .MapStatus<InvalidError>(StatusCodes.Status400BadRequest)
        .MapStatus<UnprocessableError>(StatusCodes.Status422UnprocessableEntity)
        .MapStatus<UnauthorizedError>(StatusCodes.Status401Unauthorized)
        .MapStatus<ForbiddenError>(StatusCodes.Status403Forbidden)
        .MapStatus<NotFoundError>(StatusCodes.Status404NotFound)
        .MapStatus<ConflictError>(StatusCodes.Status409Conflict)
        .MapStatus<LockedError>(StatusCodes.Status423Locked)
        .MapStatus<RateLimitError>(StatusCodes.Status429TooManyRequests)
        .MapStatus<UnavailableError>(StatusCodes.Status503ServiceUnavailable)
        .MapStatus<UpstreamError>(StatusCodes.Status502BadGateway)
        .MapStatus<Error>(StatusCodes.Status500InternalServerError);

    /// <summary>
    /// Answers errors of type <typeparamref name="TError"/>, and types derived from it, with this status code.
    /// On one level the most derived type wins.
    /// </summary>
    public ErrorMappingOptions MapStatus<TError>(int statusCode) where TError : Error
    {
        _statuses[typeof(TError)] = statusCode;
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
    /// is asked first, and of two handlers for one type the last one. Return <see langword="null"/> to leave the error to the next handler,
    /// then to the parent level and finally to the default problem response. To only change that one, use <see cref="CustomizeProblem"/>.
    /// </summary>
    public ErrorMappingOptions OnError<TError>(Func<TError, HttpContext, IResult?> handler) where TError : Error
    {
        ArgumentNullException.ThrowIfNull(handler);
        int position = _handlers.FindIndex(h => h.ErrorType.IsAssignableFrom(typeof(TError)));
        _handlers.Insert(
            position < 0 ? _handlers.Count : position,
            (typeof(TError), (error, httpContext) => error is TError typed ? handler(typed, httpContext) : null));
        return this;
    }

    /// <inheritdoc cref="OnError{TError}(Func{TError, HttpContext, IResult})"/>
    public ErrorMappingOptions OnError<TError>(Func<TError, IResult?> handler) where TError : Error
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnError<TError>((error, _) => handler(error));
    }

    // Looks at the type and its base types, up to the last one.
    internal int? StatusOf(Type errorType, Type last)
    {
        for (Type? type = errorType; type is not null; type = type == last ? null : type.BaseType)
        {
            if (_statuses.TryGetValue(type, out int statusCode))
            {
                return statusCode;
            }
        }

        return null;
    }

    internal void Customize(Error error, bool exactTypeOnly, ProblemDetails problem)
    {
        foreach ((Type errorType, Action<Error, ProblemDetails> change) in _problemChanges)
        {
            if (!exactTypeOnly || errorType == error.GetType())
            {
                change(error, problem);
            }
        }
    }

    // Asks either the handlers for this very type, or those for its kind.
    internal bool TryHandle(Error error, bool exactType, HttpContext httpContext, [NotNullWhen(true)] out IResult? answer)
    {
        foreach ((Type errorType, Func<Error, HttpContext, IResult?> handler) in _handlers)
        {
            if ((errorType == error.GetType()) == exactType && handler(error, httpContext) is { } result)
            {
                answer = result;
                return true;
            }
        }

        answer = null;
        return false;
    }
}
