#if NET11_0_OR_GREATER
namespace Lukdrasil.Results.Tests;

public class UnionTests
{
    private sealed record OrderError(int Number);

    private static string Describe(Result<int> result) => result switch
    {
        int value => $"value {value}",
        ValidationError error => $"fields {error.Fields.Count}",
        Error error => error.Code,
    };

    private static string Describe(Result<string, OrderError> result) => result switch
    {
        string value => value,
        OrderError error => $"order {error.Number}",
    };

    private static string Describe(Result result) => result switch
    {
        Unit => "done",
        Error error => error.Code,
    };

    [Fact]
    public void Switch_is_exhaustive_without_a_discard()
    {
        Assert.Equal("value 5", Describe(Result.Success(5)));
        Assert.Equal("fields 1", Describe((Result<int>)Error.Validation("a", "m")));
        Assert.Equal("C", Describe((Result<int>)Error.Conflict("C", "d")));
        Assert.Equal("x", Describe(Result<string, OrderError>.Success("x")));
        Assert.Equal("order 3", Describe(Result<string, OrderError>.Failure(new(3))));
        Assert.Equal("done", Describe(Result.Success()));
        Assert.Equal("RESULT.UNINITIALIZED", Describe(default(Result)));
    }

    [Fact]
    public void An_error_pattern_returns_early()
    {
        static Result<string> Next(Result<int> source)
        {
            if (source is Error error)
            {
                return error;
            }

            return $"#{source.Value}";
        }

        Assert.Equal("#1", Next(1).Value);
        Assert.Equal("C", Next(Error.Conflict("C", "d")).Error.Code);
    }

    [Fact]
    public void An_interface_value_converts()
    {
        static Result<IReadOnlyList<int>> Load()
        {
            IReadOnlyList<int> items = [1, 2];
            return items;
        }

        Assert.Equal(2, Load().Value.Count);
    }
}
#endif
