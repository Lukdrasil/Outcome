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

        // Of two errors of one type only the later one is public enough for a mapping of that type.
        OriginalFirst = errors is null ? [original] : [.. Enumerable.Reverse(errors).DistinctBy(e => e.GetType()).Reverse()];
    }

    public Error Original { get; }

    public Error Public { get; }

    public bool IsHidden => !ReferenceEquals(Original, Public);

    /// <summary>The original, its public error, the public error of that one and so on, each type once.</summary>
    public IReadOnlyList<Error> OriginalFirst { get; }
}
