namespace Lukdrasil.Results;

/// <summary>Reads any result type without knowing its type arguments. Meant for adapters such as the HTTP mapping.</summary>
public interface IOutcome
{
    /// <summary>Calls the visitor with the value or the error, whichever the result holds.</summary>
    TOut Accept<TOut>(IOutcomeVisitor<TOut> visitor);
}

/// <summary>Receives the content of an <see cref="IOutcome"/>.</summary>
public interface IOutcomeVisitor<out TOut>
{
    /// <summary>The result is a success. A success without data passes <see cref="Unit"/>.</summary>
    TOut Success<T>(T value);

    /// <summary>The result is a failure.</summary>
    TOut Failure<TError>(TError error) where TError : notnull;
}
