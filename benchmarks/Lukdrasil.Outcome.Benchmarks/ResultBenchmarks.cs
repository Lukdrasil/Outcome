using BenchmarkDotNet.Attributes;

namespace Lukdrasil.Outcome.Benchmarks;

// The steps an application runs on every request, on the success and on the failure path.
[MemoryDiagnoser]
public class ResultBenchmarks
{
    private readonly Error _tooLarge = Error.Conflict("ORDER.TOO_LARGE", "Too many pieces.");
    private readonly Error _notFound = Error.NotFound("USER.NOT_FOUND", "No such user.");
    private readonly Error _invalidName = Error.Validation("name", "Required.");
    private readonly Error _invalidAge = Error.Validation("age", "Must be positive.");
    private int _value = 42;

    [Benchmark]
    public Result<int> Chain() => Find(_value).Map(v => v * 2).Bind(Check).Ensure(v => v < 1000, _tooLarge);

    [Benchmark]
    public Result<int> ChainThatFails() => Find(-_value).Map(v => v * 2).Bind(Check).Ensure(v => v < 1000, _tooLarge);

    [Benchmark]
    public Result<int> Query() =>
        from a in Find(_value)
        from b in Find(_value + 1)
        select a + b;

    [Benchmark]
    public Result<int> CombineValues() => Result.Combine(Find(_value), Find(_value + 1), Find(_value + 2), (a, b, c) => a + b + c);

    [Benchmark]
    public Result CombineSuccesses() => Result.Combine(Result.Success(), Result.Success(), Result.Success());

    [Benchmark]
    public Result CombineValidationErrors() => Result.Combine(_invalidName, Result.Success(), _invalidAge);

    [Benchmark]
    public Task<Result<int>> ChainAsync() => FindAsync(_value).MapAsync(v => v * 2).BindAsync(CheckAsync).EnsureAsync(v => v < 1000, _tooLarge);

    [Benchmark]
    public bool ErrorEquals() => _notFound.Equals(_notFound) && !_invalidName.Equals(_invalidAge);

    private Result<int> Find(int id) => id > 0 ? id : _notFound;

    private static Result<int> Check(int value) => value % 2 == 0 ? value : Error.Validation("value", "Must be even.");

    private async Task<Result<int>> FindAsync(int id)
    {
        await Task.Yield();
        return Find(id);
    }

    private static Task<Result<int>> CheckAsync(int value) => Task.FromResult(Check(value));
}
