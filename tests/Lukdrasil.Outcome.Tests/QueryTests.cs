namespace Lukdrasil.Outcome.Tests;

public class QueryTests
{
    private readonly List<string> _steps = [];

    private Result<int> Number(int value) => Run("number", value > 0, value);

    private async Task<Result<string>> Text(int value)
    {
        await Task.Yield();
        return Run("text", value < 10, $"#{value}");
    }

    private Result Check(bool ok) => Run("check", ok, 0).Bind(_ => Result.Success());

    private async Task<Result> Save(bool ok)
    {
        await Task.Yield();
        return Check(ok);
    }

    private Result<T> Run<T>(string step, bool ok, T value)
    {
        _steps.Add(step);
        return ok ? value : Error.Conflict(step, "d");
    }

    [Fact]
    public void Synchronous_steps_give_a_result_without_a_task()
    {
        Result<int> sum =
            from a in Number(1)
            from _ in Check(true)
            from b in Number(a + 1)
            let c = a + b
            select c * 10;

        Assert.Equal(30, sum.Value);
    }

    [Fact]
    public async Task Synchronous_and_asynchronous_steps_mix()
    {
        Task<Result<string>> text =
            from a in Number(1)
            from t in Text(a)
            from _ in Save(true)
            from b in Number(2)
            from __ in Check(true)
            from u in Text(b)
            select $"{t}{u}";

        Assert.Equal("#1#2", (await text).Value);
    }

    [Fact]
    public async Task A_query_can_start_with_a_step_without_a_value()
    {
        Result<int> four = from _ in Check(true) from __ in Check(true) from a in Number(4) select a;
        Result<int> one = from _ in Check(true) select 1;

        Assert.Equal(4, four.Value);
        Assert.Equal(1, one.Value);
        Assert.Equal("#5", (await (from _ in Check(true) from t in Text(5) select t)).Value);
        Assert.Equal(6, (await (from _ in Check(true) from __ in Save(true) select 6)).Value);
        Assert.Equal(7, (await (from _ in Save(true) select 7)).Value);
        Assert.Equal(8, (await (from _ in Save(true) from a in Number(8) select a)).Value);
        Assert.Equal(9, (await (from _ in Save(true) from __ in Check(true) select 9)).Value);
        Assert.Equal("#3", (await (from _ in Save(true) from t in Text(3) select t)).Value);
        Assert.Equal(2, (await (from _ in Save(true) from __ in Save(true) select 2)).Value);
        Assert.Equal("#4!", (await (from t in Text(4) select t + "!")).Value);
    }

    [Fact]
    public async Task The_first_failure_ends_the_query()
    {
        Result<int> result = await (
            from a in Number(1)
            from t in Text(10)
            from _ in Save(true)
            select a);

        Assert.Equal("text", result.Error.Code);
        Assert.Equal(["number", "text"], _steps);
    }
}
