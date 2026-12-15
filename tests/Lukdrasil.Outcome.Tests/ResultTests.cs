using System.Text.Json;

namespace Lukdrasil.Outcome.Tests;

public class ResultTests
{
    private static readonly Error _notFound = Error.NotFound("USER.NOT_FOUND", "No such user.");

    private static Result<int> Parse(string text) =>
        int.TryParse(text, out int number) ? number : Error.Invalid("NUMBER.INVALID", $"'{text}' is not a number.");

    private static Result Check(bool ok) => ok ? Result.Success() : _notFound;

    [Fact]
    public void Value_and_error_convert_implicitly()
    {
        Assert.Equal(5, Parse("5").Value);
        Assert.Equal("NUMBER.INVALID", Parse("x").Error.Code);
        Assert.Same(_notFound, Check(false).Error);
        Assert.True(Check(true).IsSuccess);
    }

    [Fact]
    public void Default_is_a_failure_not_a_success()
    {
        Assert.False(default(Result).IsSuccess);
        Assert.Equal("RESULT.UNINITIALIZED", default(Result).Error.Code);
        Assert.Equal("RESULT.UNINITIALIZED", default(Result<int>).Error.Code);
    }

    [Fact]
    public void Reading_the_wrong_side_throws_and_names_the_error()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => Parse("x").Value);
        Assert.Contains("NUMBER.INVALID", failure.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => Parse("1").Error);
        Assert.Throws<InvalidOperationException>(() => Check(true).Error);
    }

    [Fact]
    public void Null_error_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Failure(null!));
        Assert.Throws<ArgumentNullException>(() => Result<int>.Failure(null!));
    }

    [Fact]
    public void TryGetValue_supports_the_early_return_style()
    {
        static Result<string> Describe(Result<int> source)
        {
            if (!source.TryGetValue(out int value, out Error? error))
            {
                return error;
            }

            return $"#{value}";
        }

        Assert.Equal("#7", Describe(7).Value);
        Assert.Same(_notFound, Describe(_notFound).Error);
    }

    [Fact]
    public void Result_without_a_value_converts_to_the_generic_form_and_back()
    {
        static Result<T> Traced<T>(Result<T> result) => result;

        Result done = Traced<Unit>(Check(true));
        Result failed = Traced<Unit>(Check(false));

        Assert.True(done.IsSuccess);
        Assert.Same(_notFound, failed.Error);
    }

    // Bug 1: the generated ToString read the throwing getters.
    [Fact]
    public void ToString_never_throws()
    {
        Assert.Equal("Success", Result.Success().ToString());
        Assert.Equal("Success(5)", Parse("5").ToString());
        Assert.StartsWith("Failure(NotFoundError { Code = USER.NOT_FOUND", Check(false).ToString(), StringComparison.Ordinal);
        Assert.Contains("UNINITIALIZED", default(Result<int>).ToString(), StringComparison.Ordinal);
    }

    // Bug 1: serialization failed with an unrelated InvalidOperationException.
    [Fact]
    public void Serialization_fails_with_the_way_out()
    {
        Assert.Contains("not serializable", Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(Parse("5"))).Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(Result.Success()));
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<Result<int>>("{}"));
    }

    // Bug 2: Map, Bind and MapError dropped the state. The type of the error replaced it, so it cannot get lost.
    [Fact]
    public void Combinators_keep_the_error()
    {
        Result<int> failed = _notFound;

        Assert.Same(_notFound, failed.Map(v => v + 1).Error);
        Assert.Same(_notFound, failed.Bind(v => Parse("1")).Error);
        Assert.Same(_notFound, failed.Bind(v => Result.Success()).Error);
        Assert.Equal("X", Assert.IsType<NotFoundError>(failed.MapError(e => e with { Code = "X" }).Error).Code);
    }

    [Fact]
    public void Combinators_transform_the_value()
    {
        Assert.Equal(6, Parse("5").Map(v => v + 1).Value);
        Assert.Equal(6, Parse("5").Bind(v => Parse("6")).Value);
        Assert.Equal(5, Parse("5").MapError(_ => _notFound).Value);
        Assert.Equal("5", Parse("5").Match(v => v.ToString(), e => e.Code));
        Assert.Equal("NUMBER.INVALID", Parse("x").Match(v => v.ToString(), e => e.Code));
        Assert.Equal("ok", Check(true).Match(() => "ok", e => e.Code));
    }

    // Bug 3: a failure of the inner operation was reported with the state of the outer success.
    [Fact]
    public void Void_bind_returns_the_inner_result()
    {
        Result bound = Result.Success().Bind(() => Check(false));

        Assert.False(bound.IsSuccess);
        Assert.IsType<NotFoundError>(bound.Error);
        Assert.Same(_notFound, Result.Success().Bind<int>(() => _notFound).Error);
        Assert.Same(_notFound, Check(false).Bind(() => throw new InvalidOperationException("must not run")).Error);
        Assert.Equal("X", Check(false).MapError(e => e with { Code = "X" }).Error.Code);
        Assert.True(Check(true).MapError(_ => _notFound).IsSuccess);
    }

    // Bug 7: And threw on a success, and changed the left operand.
    [Fact]
    public void Combine_merges_validation_errors_and_leaves_the_inputs_alone()
    {
        Result name = Error.Validation("name", "Required.");
        Result age = Error.Validation("age", "Must be positive.");

        Result combined = Result.Combine(Result.Success(), name, age);

        Assert.Equal(["name", "age"], Assert.IsType<InvalidError>(combined.Error).Fields.Select(f => f.Field));
        Assert.Single(((InvalidError)name.Error).Fields);
        Assert.True(Result.Combine(Result.Success(), Result.Success()).IsSuccess);
        Assert.Same(_notFound, Result.Combine(name, _notFound, age).Error);
        Assert.Equal("OTHER", Result.Combine(name, Error.Invalid("OTHER", "Not about a field.")).Error.Code);
    }

    // Every validation error was built again, so its type, code and data were lost.
    [Fact]
    public void Combine_merges_only_plain_validation_errors()
    {
        Error name = Error.Validation("name", "Required.").With("hint", 1).With("name", 1);
        Error age = Error.Validation("age", "Positive.").With("hint", 2).With("age", 2);
        Error rule = new UnprocessableError("RULE", "d") { Fields = [new("a", "m")] };

        Assert.Same(name, Result.Combine(Result.Success(), name).Error);
        Assert.Same(rule, Result.Combine(rule, Result.Success()).Error);
        Assert.Same(rule, Result.Combine(name, rule, age).Error);

        Error merged = Result.Combine(name, age).Error;
        Assert.Equal(["name", "age"], Assert.IsType<InvalidError>(merged).Fields.Select(f => f.Field));
        Assert.Equal(new Dictionary<string, object?> { ["hint"] = 1, ["name"] = 1, ["age"] = 2 }, merged.Details);
    }

    [Fact]
    public void Combine_makes_one_value_or_reports_the_fields_of_all()
    {
        static Result<string> Text(string field, string text) => text.Length > 0 ? text : Error.Validation(field, "Required.");
        static string[] Fields<T>(Result<T> result) => [.. Assert.IsType<InvalidError>(result.Error).Fields.Select(f => f.Field)];

        Assert.Equal("a1", Result.Combine(Text("x", "a"), Parse("1"), (a, b) => $"{a}{b}").Value);
        Assert.Equal("abc", Result.Combine(Text("x", "a"), Text("y", "b"), Text("z", "c"), (a, b, c) => a + b + c).Value);
        Assert.Equal("abcd", Result.Combine(Text("x", "a"), Text("y", "b"), Text("z", "c"), Text("w", "d"), (a, b, c, d) => a + b + c + d).Value);

        Assert.Equal(["x", "y"], Fields(Result.Combine(Text("x", ""), Text("y", ""), (a, b) => a + b)));
        Assert.Equal(["x", "z"], Fields(Result.Combine(Text("x", ""), Text("y", "b"), Text("z", ""), (a, b, c) => a + b + c)));
        Assert.Equal(["y", "w"], Fields(Result.Combine(Text("x", "a"), Text("y", ""), Text("z", "c"), Text("w", ""), (a, b, c, d) => a + b + c + d)));
        Assert.Same(_notFound, Result.Combine(Text("x", ""), (Result<int>)_notFound, (a, b) => a + b).Error);
    }

    // Bug 10: ContinueWith wrapped the exception in an AggregateException.
    [Fact]
    public async Task Async_combinators_surface_the_original_exception()
    {
        static Task<Result<int>> Fail() => Task.FromException<Result<int>>(new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() => Fail().MapAsync(v => v));
        await Assert.ThrowsAsync<TimeoutException>(() => Fail().MapErrorAsync(e => e));
        await Assert.ThrowsAsync<TimeoutException>(() => Fail().BindAsync(v => Task.FromResult(Parse("1"))));
        await Assert.ThrowsAsync<TimeoutException>(() => Parse("1").BindAsync(_ => Fail()));
    }

    [Fact]
    public async Task Async_combinators_chain()
    {
        static Task<Result<int>> Load(int id) => Task.FromResult(id > 0 ? Result.Success(id) : _notFound);

        Assert.Equal("20", (await Load(1).BindAsync(v => Load(v + 1)).MapAsync(v => $"{v}0")).Value);
        Assert.Equal("X", (await Load(0).BindAsync(Load).MapErrorAsync(e => e with { Code = "X" })).Error.Code);
        Assert.True((await Load(1).BindAsync(_ => Task.FromResult(Result.Success()))).IsSuccess);
    }

    [Fact]
    public async Task Async_steps_on_a_result_in_hand()
    {
        Result<int> failed = _notFound;

        Assert.Equal(6, (await Parse("5").MapAsync(async v => { await Task.Yield(); return v + 1; })).Value);
        Assert.Same(_notFound, (await failed.MapAsync(Task.FromResult)).Error);
        Assert.Same(_notFound, (await failed.BindAsync(v => Task.FromResult(Result.Success()))).Error);
        Assert.Equal(5, (await Check(true).BindAsync(() => Task.FromResult(Parse("5")))).Value);
        Assert.Same(_notFound, (await Check(false).BindAsync(() => Task.FromResult(Result.Success()))).Error);
    }

    [Fact]
    public async Task Async_chain_starts_from_a_result_without_a_value()
    {
        static Task<Result> Save(bool ok) => Task.FromResult(Check(ok));

        Assert.Equal(6, (await Save(true).BindAsync(() => Parse("5")).MapAsync(v => Task.FromResult(v + 1))).Value);
        Assert.True((await Save(true).BindAsync(() => Save(true)).BindAsync(() => Check(true))).IsSuccess);
        Assert.Same(_notFound, (await Save(false).BindAsync(() => Task.FromResult(Parse("5"))).BindAsync(v => Check(true))).Error);
        Assert.Equal("X", (await Save(false).MapErrorAsync(e => e with { Code = "X" })).Error.Code);
    }

    [Fact]
    public async Task Ensure_checks_a_success_and_passes_a_failure_on()
    {
        Error odd = Error.Conflict("ODD", "d");
        Result<int> failed = _notFound;

        Assert.Equal(4, Parse("4").Ensure(v => v % 2 == 0, odd).Value);
        Assert.Same(odd, Parse("5").Ensure(v => v % 2 == 0, odd).Error);
        Assert.Equal("ODD.5", Parse("5").Ensure(v => v % 2 == 0, v => Error.Conflict($"ODD.{v}", "d")).Error.Code);
        Assert.Same(_notFound, failed.Ensure(_ => throw new InvalidOperationException("must not run"), odd).Error);
        Assert.Same(odd, (await Task.FromResult(Parse("5")).EnsureAsync(v => v % 2 == 0, odd)).Error);
    }

    [Fact]
    public void Results_compare_by_content()
    {
        Assert.Equal(Parse("5"), Parse("5"));
        Assert.NotEqual(Parse("5"), Parse("6"));
        Assert.Equal(Check(false), Check(false));
        Assert.NotEqual(Result.Success(), default);
        Assert.NotEqual(Result.Success(0), default);
    }
}
