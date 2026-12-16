using System.Text;

namespace Lukdrasil.Outcome;

/// <summary>The input is wrong. Answers 400.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record InvalidError(string Code, string Description) : Error(Code, Description)
{
    private readonly FieldError[] _fields = [];

    // The factories hand over an array of their own, so it is not copied again.
    internal InvalidError(string code, string description, FieldError[] fields) : this(code, description) => _fields = fields;

    /// <summary>The rejected fields, in the order they were reported. Empty when the error is not about fields.</summary>
    public IReadOnlyList<FieldError> Fields { get => _fields; init => _fields = value is null ? [] : [.. value]; }

    /// <inheritdoc/>
    public virtual bool Equals(InvalidError? other) => base.Equals(other) && FieldSpan.SequenceEqual(other.FieldSpan);

    internal ReadOnlySpan<FieldError> FieldSpan => _fields;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Fields.Count);

    /// <inheritdoc/>
    protected override bool PrintMembers(StringBuilder builder)
    {
        base.PrintMembers(builder);
        foreach (FieldError field in Fields)
        {
            builder.Append(", ").Append(field.Field).Append(": ").Append(field.Message);
        }

        return true;
    }
}

/// <summary>One rejected field.</summary>
/// <param name="Field">The name of the field as the client knows it.</param>
/// <param name="Message">Why the value was rejected.</param>
/// <param name="Code">Optional machine-readable code of the rule.</param>
public sealed record FieldError(string Field, string Message, string? Code = null);

/// <summary>The input is well-formed but breaks a rule. Answers 422.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record UnprocessableError(string Code, string Description) : InvalidError(Code, Description);

/// <summary>The caller is not signed in. Answers 401.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record UnauthorizedError(string Code, string Description) : Error(Code, Description);

/// <summary>The caller may not do this. Answers 403.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record ForbiddenError(string Code, string Description) : Error(Code, Description);

/// <summary>The thing does not exist. Answers 404.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record NotFoundError(string Code, string Description) : Error(Code, Description);

/// <summary>The current state does not allow it. Answers 409.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record ConflictError(string Code, string Description) : Error(Code, Description);

/// <summary>The thing is locked. Answers 423.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record LockedError(string Code, string Description) : ConflictError(Code, Description);

/// <summary>The caller exceeded a limit. Answers 429.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record RateLimitError(string Code, string Description) : Error(Code, Description);

/// <summary>Something we depend on is down; a retry may help. Answers 503.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record UnavailableError(string Code, string Description) : Error(Code, Description);

/// <summary>Another system answered wrongly. Answers 502.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record UpstreamError(string Code, string Description) : UnavailableError(Code, Description);

/// <summary>Our own failure. Answers 500.</summary>
/// <inheritdoc cref="Error(string, string)"/>
public record FailureError(string Code, string Description) : Error(Code, Description);
