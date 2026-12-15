using System.Diagnostics.CodeAnalysis;

using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Results;

/// <summary>How the endpoints of one group answer errors. A nested group adds to, and overrides, its parent.</summary>
public sealed class ResultMappingOptions
{
    private readonly List<(Type ErrorType, Func<object, HttpContext, IResult?> Handler)> _handlers = [];

    /// <summary>Status codes that differ from the default of an <see cref="ErrorKind"/>.</summary>
    public IDictionary<ErrorKind, int> StatusCodes { get; } = new Dictionary<ErrorKind, int>();

    /// <summary>
    /// Answers errors of type <typeparamref name="TError"/>, and types derived from it. Return <see langword="null"/> to leave the
    /// error to the next handler, then to the parent group and finally to the default problem response.
    /// </summary>
    public ResultMappingOptions OnError<TError>(Func<TError, HttpContext, IResult?> handler) where TError : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers.Add((typeof(TError), (error, httpContext) => error is TError typed ? handler(typed, httpContext) : null));
        return this;
    }

    /// <inheritdoc cref="OnError{TError}(Func{TError, HttpContext, IResult})"/>
    public ResultMappingOptions OnError<TError>(Func<TError, IResult?> handler) where TError : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnError<TError>((error, _) => handler(error));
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
