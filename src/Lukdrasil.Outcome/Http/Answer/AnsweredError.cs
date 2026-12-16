namespace Lukdrasil.Outcome;

// An error on its way to the client: the original is for the log, the public one for the client.
internal sealed class AnsweredError
{
    private const int MaxPublicErrors = 16;

    public AnsweredError(Error original)
    {
        Original = original;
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

        OriginalFirst = errors is null ? [original] : EachTypeOnce(errors);
    }

    public Error Original { get; }

    public Error Public { get; }

    public bool IsHidden => !ReferenceEquals(Original, Public);

    /// <summary>The original, its public error, the public error of that one and so on, each type once.</summary>
    public Error[] OriginalFirst { get; }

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
