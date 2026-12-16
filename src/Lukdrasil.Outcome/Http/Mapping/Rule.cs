namespace Lukdrasil.Outcome;

/// <summary>What to do with errors of a type and the types derived from it.</summary>
internal readonly record struct Rule<T>(Type ErrorType, T Action);
