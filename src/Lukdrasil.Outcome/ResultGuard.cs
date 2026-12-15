namespace Lukdrasil.Outcome;

internal static class ResultGuard
{
    public static InvalidOperationException NoValue(object? error) =>
        new($"The result is a failure and has no value: {error}");

    public static InvalidOperationException NoError() =>
        new("The result is a success and has no error.");

    public static InvalidOperationException Uninitialized() =>
        new("The result was never assigned (default value).");
}
