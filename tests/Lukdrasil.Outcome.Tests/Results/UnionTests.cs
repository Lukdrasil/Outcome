namespace Lukdrasil.Outcome.Tests;

public class UnionTests
{
    private static string Describe(Result<int> result) => result switch
    {
        int value => $"value {value}",
        InvalidError error => $"fields {error.Fields.Count}",
        Error error => error.Code,
    };

    // The cases of the error can stand next to the value.
    private static string Flat(Result<int> result) => result switch
    {
        int value => $"value {value}",
        InvalidError or UnauthorizedError or ForbiddenError => "caller",
        NotFoundError or ConflictError or RateLimitError => "state",
        UnavailableError or FailureError => "us",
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
        Assert.Equal(["value 5", "state", "us"], new Result<int>[] { 5, Error.Locked("C", "d"), Error.Upstream("C", "d") }.Select(Flat));
        Assert.Equal("done", Describe(Result.Success()));
        Assert.Equal("RESULT.UNINITIALIZED", Describe(default(Result)));
    }

    [Fact]
    public void An_absent_optional_value_is_a_success_and_matches_null()
    {
        static string Describe(Result<string?> result) => result switch
        {
            null => "absent",
            string value => value,
            Error error => error.Code,
        };

        Assert.True(Result<string?>.Success(null).IsSuccess);
        Assert.Equal("absent", Describe(Result<string?>.Success(null)));
        Assert.Equal("x", Describe("x"));
        Assert.Equal("C", Describe(Error.Conflict("C", "d")));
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
