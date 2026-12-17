namespace Lukdrasil.Outcome;

// What an endpoint filter reads from a result it gets as an object, without knowing the type of its value.
internal interface IOutcome
{
    /// <summary>Whether the operation succeeded.</summary>
    bool IsSuccess { get; }

    /// <summary>The value of a success.</summary>
    object? Value { get; }

    /// <summary>The error of a failure.</summary>
    Error Error { get; }
}
