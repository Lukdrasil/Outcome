namespace Lukdrasil.Outcome;

// An error on its way to the client: the original is for the log, the public one for the client.
internal sealed class AnsweredError
{
    private const int MaxPublicErrors = 16;

    private readonly Error _original;

    // Null when the original is the only one, which is most errors.
    private readonly Error[]? _chain;

    public AnsweredError(Error original)
    {
        _original = original;
        Public = original;
        List<Error>? errors = null;
        while (Public.PublicError is { } next && !next.Equals(Public))
        {
            errors ??= [original];
            errors.Add(errors.Count < MaxPublicErrors
                ? next
                : throw new InvalidOperationException($"The {nameof(Error.PublicError)} of {original.GetType()} never ends."));
            Public = next;
        }

        _chain = errors is null ? null : EachTypeOnce(errors);
    }

    public Error Original => _original;

    public Error Public { get; }

    public bool IsHidden => !ReferenceEquals(Original, Public);

    /// <summary>The original, its public error, the public error of that one and so on, each type once.</summary>
    public ReadOnlySpan<Error> OriginalFirst => _chain is null ? new ReadOnlySpan<Error>(in _original) : _chain;

    // Of two errors of one type only the later one is public enough for a mapping of that type.
    private static Error[] EachTypeOnce(List<Error> errors)
    {
        for (int i = errors.Count - 2; i >= 0; i--)
        {
            for (int later = i + 1; later < errors.Count; later++)
            {
                if (errors[later].GetType() == errors[i].GetType())
                {
                    errors.RemoveAt(i);
                    break;
                }
            }
        }

        return [.. errors];
    }
}
