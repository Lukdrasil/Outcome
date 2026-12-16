namespace Lukdrasil.Outcome;

internal static class ResultGuard
{
    public static InvalidOperationException NoValue(Error error) =>
        new($"The result is a failure and has no value: {error}");

    public static InvalidOperationException NoError() =>
        new("The result is a success and has no error.");

    public static InvalidOperationException NoError<T>(T value) =>
        new($"The result is a success and has no error. Its value: {value}");
}
