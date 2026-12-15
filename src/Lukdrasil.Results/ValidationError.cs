namespace Lukdrasil.Results;

/// <summary>One rejected field.</summary>
/// <param name="Field">The name of the field as the client knows it.</param>
/// <param name="Message">Why the value was rejected.</param>
/// <param name="Code">Optional machine-readable code of the rule.</param>
public sealed record FieldError(string Field, string Message, string? Code = null);

/// <summary>An <see cref="Error"/> of kind <see cref="ErrorKind.Invalid"/> that names the rejected fields.</summary>
public sealed record ValidationError : Error
{
    /// <summary>The code of every <see cref="ValidationError"/> unless changed by <c>with</c>.</summary>
    public const string DefaultCode = "VALIDATION.FAILED";

    /// <summary>Creates the error from the rejected fields.</summary>
    /// <exception cref="ArgumentException"><paramref name="fields"/> is empty.</exception>
    public ValidationError(IReadOnlyList<FieldError> fields)
        : base(DefaultCode, "One or more validation errors occurred.", ErrorKind.Invalid)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count == 0)
        {
            throw new ArgumentException("A validation error needs at least one field.", nameof(fields));
        }

        Fields = fields;
    }

    /// <summary>The rejected fields, in the order they were reported.</summary>
    public IReadOnlyList<FieldError> Fields { get; }

    /// <inheritdoc/>
    public bool Equals(ValidationError? other) =>
        base.Equals(other) && Fields.SequenceEqual(other.Fields);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(base.GetHashCode());
        foreach (FieldError field in Fields)
        {
            hash.Add(field);
        }

        return hash.ToHashCode();
    }
}
