using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Results;

/// <summary>An expected failure: a stable <paramref name="Code"/> for machines and a <paramref name="Description"/> for people.</summary>
/// <param name="Code">Stable machine-readable code, for example <c>USER.NOT_FOUND</c>.</param>
/// <param name="Description">Human-readable description.</param>
/// <param name="Kind">The category of the failure.</param>
public record Error(string Code, string Description, ErrorKind Kind = ErrorKind.Failure)
{
    // The error of default(Result): a result nobody assigned must never read as a success.
    internal static readonly Error Uninitialized =
        new("RESULT.UNINITIALIZED", "The result was never assigned (default value).");

    /// <summary>
    /// This error as a response, for a handler that returns <see cref="IResult"/>. A handler that returns a result does not need it.
    /// </summary>
    public IResult ToHttpResult() => Result.Failure(this);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Failure"/>.</summary>
    public static Error Failure(string code, string description) => new(code, description);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Invalid"/>.</summary>
    public static Error Invalid(string code, string description) => new(code, description, ErrorKind.Invalid);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Unauthorized"/>.</summary>
    public static Error Unauthorized(string code, string description) => new(code, description, ErrorKind.Unauthorized);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Forbidden"/>.</summary>
    public static Error Forbidden(string code, string description) => new(code, description, ErrorKind.Forbidden);

    /// <summary>Creates an error of kind <see cref="ErrorKind.NotFound"/>.</summary>
    public static Error NotFound(string code, string description) => new(code, description, ErrorKind.NotFound);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Conflict"/>.</summary>
    public static Error Conflict(string code, string description) => new(code, description, ErrorKind.Conflict);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Unprocessable"/>.</summary>
    public static Error Unprocessable(string code, string description) => new(code, description, ErrorKind.Unprocessable);

    /// <summary>Creates an error of kind <see cref="ErrorKind.TooManyRequests"/>.</summary>
    public static Error TooManyRequests(string code, string description) => new(code, description, ErrorKind.TooManyRequests);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Upstream"/>.</summary>
    public static Error Upstream(string code, string description) => new(code, description, ErrorKind.Upstream);

    /// <summary>Creates an error of kind <see cref="ErrorKind.Unavailable"/>.</summary>
    public static Error Unavailable(string code, string description) => new(code, description, ErrorKind.Unavailable);

    /// <summary>Creates a validation error for one field.</summary>
    public static ValidationError Validation(string field, string message, string? code = null) =>
        new([new FieldError(field, message, code)]);

    /// <summary>Creates a validation error for several fields.</summary>
    public static ValidationError Validation(IEnumerable<FieldError> fields) => new([.. fields]);
}
