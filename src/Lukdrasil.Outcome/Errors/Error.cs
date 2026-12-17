using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;

namespace Lukdrasil.Outcome;

/// <summary>
/// An expected failure. A C# union of a closed set of cases, so a <c>switch</c> over them needs no default branch: <see cref="InvalidError"/>,
/// <see cref="UnauthorizedError"/>, <see cref="ForbiddenError"/>, <see cref="NotFoundError"/>, <see cref="ConflictError"/>,
/// <see cref="RateLimitError"/>, <see cref="UnavailableError"/> and <see cref="FailureError"/>.
/// </summary>
/// <remarks>
/// An application adds its own errors by deriving from the case they belong to. The factories return <see cref="Error"/>, so both
/// branches of a conditional have one type; <c>new NotFoundError(code, description)</c> gives the case itself.
/// </remarks>
/// <param name="Code">Stable machine-readable code, for example <c>USER.NOT_FOUND</c>.</param>
/// <param name="Description">Human-readable description.</param>
[Union]
[JsonConverter(typeof(ErrorConverter))]
public closed record Error(string Code, string Description) : IResult, IEndpointMetadataProvider, Error.IUnionMembers
{
    // The error of default(Result): a result nobody assigned must never read as a success.
    internal static readonly Error Uninitialized =
        new FailureError("RESULT.UNINITIALIZED", "The result was never assigned (default value).");

    /// <summary>Data for the client, next to the code and the description. Added by <see cref="With"/>.</summary>
    public IReadOnlyDictionary<string, object?> Details { get; private init; } = ReadOnlyDictionary<string, object?>.Empty;

    /// <summary>
    /// What the client gets instead of this error; by default this error itself. When the public error has a public error too, the client gets
    /// that one. The log keeps the original. A mapping for this very type still applies; a mapping for its kind sees the public error only.
    /// </summary>
    /// <example><code>protected override Error PublicError => OrderErrors.NotFound;</code></example>
    protected internal virtual Error PublicError => this;

    /// <summary>
    /// Adds data of this error to its response. Not called for a 5xx, which tells the client the code only. The status cannot be changed here:
    /// use <see cref="ErrorStatusAttribute"/>.
    /// </summary>
    /// <example><code>protected override void WriteTo(ProblemDetails problem) => problem.Extensions["limit"] = Limit;</code></example>
    protected internal virtual void WriteTo(ProblemDetails problem)
    {
    }

    /// <summary>
    /// Adds data of this error to its response, after the data of <see cref="With"/> and before a customization of the problem. Not called for
    /// a 5xx, which tells the client the code only.
    /// </summary>
    /// <param name="details">The data of the response. A name of a member of the response, for example <c>status</c>, is refused.</param>
    /// <example><code>protected override void WriteDetails(IDictionary&lt;string, object?&gt; details) => details["limit"] = Limit;</code></example>
    protected internal virtual void WriteDetails(IDictionary<string, object?> details)
    {
    }

    /// <summary>Adds data for the client. The response carries it under this name.</summary>
    /// <exception cref="ArgumentException">The problem response has a member of that name in any case, for example <c>status</c> or <c>Status</c>.</exception>
    /// <example><code>return Error.RateLimited("ORDER.QUOTA", "Too many pieces.").With("limit", 10);</code></example>
    public Error With(string name, object? value) => ProblemMembers.Contains(name)
        ? throw new ArgumentException($"'{name}' is a member of the problem response. Use another name.", nameof(name))
        : this with { Details = new Dictionary<string, object?>(Details, StringComparer.Ordinal) { [name] = value }.AsReadOnly() };

    /// <summary>The input is wrong: 400.</summary>
    public static Error Invalid(string code, string description) => new InvalidError(code, description);

    /// <summary>One field of the input is wrong: 400 with the field.</summary>
    public static Error Validation(string field, string message, string? code = null) =>
        Validation([new FieldError(field, message, code)]);

    /// <summary>Several fields of the input are wrong: 400 with the fields.</summary>
    /// <exception cref="ArgumentException">There is no field.</exception>
    public static Error Validation(IEnumerable<FieldError> fields)
    {
        FieldError[] rejected = [.. fields];
        return rejected.Length > 0
            ? Validated(rejected)
            : throw new ArgumentException("A validation error needs at least one field.", nameof(fields));
    }

    // The data of the first one wins, as its other properties would. Each has a field, as only such errors are merged.
    internal static Error Merge(ReadOnlySpan<InvalidError> errors)
    {
        int count = 0;
        foreach (InvalidError error in errors)
        {
            count += error.FieldSpan.Length;
        }

        FieldError[] fields = new FieldError[count];
        Dictionary<string, object?>? details = null;
        int at = 0;
        foreach (InvalidError error in errors)
        {
            ReadOnlySpan<FieldError> own = error.FieldSpan;
            own.CopyTo(fields.AsSpan(at));
            at += own.Length;

            if (error.Details.Count == 0)
            {
                continue;
            }

            foreach ((string name, object? value) in error.Details)
            {
                (details ??= new(StringComparer.Ordinal)).TryAdd(name, value);
            }
        }

        Error merged = Validated(fields);
        return details is null ? merged : merged with { Details = details.AsReadOnly() };
    }

    private static InvalidError Validated(FieldError[] fields) =>
        new("VALIDATION.FAILED", "One or more validation errors occurred.", fields);

    /// <summary>The input is well-formed but breaks a rule: 422.</summary>
    public static Error Unprocessable(string code, string description) => new UnprocessableError(code, description);

    /// <summary>The caller is not signed in: 401.</summary>
    public static Error Unauthorized(string code, string description) => new UnauthorizedError(code, description);

    /// <summary>The caller may not do this: 403.</summary>
    public static Error Forbidden(string code, string description) => new ForbiddenError(code, description);

    /// <summary>The thing does not exist: 404.</summary>
    public static Error NotFound(string code, string description) => new NotFoundError(code, description);

    /// <summary>The current state does not allow it: 409.</summary>
    public static Error Conflict(string code, string description) => new ConflictError(code, description);

    /// <summary>The thing is locked: 423.</summary>
    public static Error Locked(string code, string description) => new LockedError(code, description);

    /// <summary>The caller exceeded a limit: 429.</summary>
    public static Error RateLimited(string code, string description) => new RateLimitError(code, description);

    /// <summary>Something we depend on is down, a retry may help: 503.</summary>
    public static Error Unavailable(string code, string description) => new UnavailableError(code, description);

    /// <summary>Another system answered wrongly: 502.</summary>
    public static Error Upstream(string code, string description) => new UpstreamError(code, description);

    /// <summary>Our own failure: 500.</summary>
    public static Error Failure(string code, string description) => new FailureError(code, description);

    /// <inheritdoc/>
    public virtual bool Equals(Error? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || EqualityContract != other.EqualityContract || Code != other.Code || Description != other.Description)
        {
            return false;
        }

        // Mostly both are the empty default.
        if (ReferenceEquals(Details, other.Details))
        {
            return true;
        }

        if (Details.Count != other.Details.Count)
        {
            return false;
        }

        foreach ((string name, object? value) in Details)
        {
            if (!other.Details.TryGetValue(name, out object? otherValue) || !Equals(value, otherValue))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(EqualityContract, Code, Description);

    /// <summary>Writes the members for <see cref="object.ToString"/>.</summary>
    protected virtual bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Code = ").Append(Code).Append(", Description = ").Append(Description);
        foreach ((string name, object? value) in Details)
        {
            builder.Append(", ").Append(name).Append(" = ").Append(value);
        }

        return true;
    }

    Task IResult.ExecuteAsync(HttpContext httpContext) => HttpAnswer.WriteErrorAsync(this, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) => EndpointDescription.DescribeProblem(builder);

    object? IUnionMembers.Value => this;

    /// <summary>The contract the C# compiler uses for union patterns. Not meant to be called.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface IUnionMembers
    {
        /// <summary>Compiler contract.</summary>
        static Error Create(InvalidError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(UnauthorizedError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(ForbiddenError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(NotFoundError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(ConflictError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(RateLimitError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(UnavailableError value) => value;

        /// <summary>Compiler contract.</summary>
        static Error Create(FailureError value) => value;

        /// <summary>Compiler contract.</summary>
        object? Value { get; }
    }
}
