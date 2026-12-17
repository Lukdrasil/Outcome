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
        string message = Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(Parse("5"))).Message;
        Assert.Contains("not serializable", message, StringComparison.Ordinal);
        Assert.Contains("WithOutcome()", message, StringComparison.Ordinal);
        Assert.Contains("ToHttpResult()", message, StringComparison.Ordinal);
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

        Result both = Error.Validation([new("first", "Required."), new("last", "Required.")]);
        Assert.Equal(["first", "last", "age"], ((InvalidError)Result.Combine(both, age).Error).Fields.Select(f => f.Field));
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

    // Generated endpoint code (the Request Delegate Generator of Native AOT) checks result == null. null became an Error and threw.
    [Fact]
    public void A_result_is_never_null()
    {
        Assert.False(Check(true) == null);
        Assert.False(Parse("x") == null);
        Assert.True(Check(false) != null);
        // Generated endpoint code checks result == null; a default result must still reach the response.
        Assert.False(default(Result) == null);
        Assert.False(null == default(Result<string>));
        // The default literal binds to the same operator as null.
        Assert.False(default(Result<string>) == default);
        Assert.True(default(Result<string>) == default(Result<string>));
        Assert.True(Check(false) == _notFound);
        Assert.True(_notFound == Check(false));
        Assert.False(Parse("1") == _notFound);
        Assert.True(_notFound != Parse("1"));
    }

    [Fact]
    public void Results_that_read_the_same_are_equal()
    {
        Result unset = default;
        Assert.Equal(unset, Result.Failure(unset.Error));
        Assert.Equal(unset.GetHashCode(), Result.Failure(unset.Error).GetHashCode());
        Result<int> unsetValue = default;
        Assert.Equal(unsetValue, Result<int>.Failure(unsetValue.Error));
        Assert.Equal(unsetValue.GetHashCode(), Result<int>.Failure(unsetValue.Error).GetHashCode());
        Assert.Equal(Result.Success("a"), Result.Success("a"));
        Assert.NotEqual(Result.Success("a"), Result.Success("b"));
        Assert.NotEqual(Result<string>.Failure(_notFound), Result.Success("a"));
    }

    [Fact]
    public void A_result_without_a_value_has_the_steps_of_one_with_a_value()
    {
        Assert.Equal(5, Check(true).Map(() => 5).Value);
        Assert.Same(_notFound, Check(false).Map(() => 5).Error);
        Assert.Same(_notFound, Check(true).Ensure(() => false, _notFound).Error);
        Assert.True(Check(true).Ensure(() => true, _notFound).IsSuccess);

        Assert.False(Check(true).IsFailure(out _));
        Assert.True(Check(false).IsFailure(out Error? error));
        Assert.Same(_notFound, error);
        Assert.True(Parse("x").IsFailure(out error));
        Assert.Equal("NUMBER.INVALID", error.Code);
    }

    [Fact]
    public async Task Ensure_takes_an_asynchronous_condition_or_a_check()
    {
        static Task<bool> IsFree(int id) => Task.FromResult(id != 3);
        static Result CheckSmall(int id) => id < 10 ? Result.Success() : Error.Invalid("BIG", "Too big.");

        Assert.Equal(1, (await Parse("1").EnsureAsync(IsFree, _notFound)).Value);
        Assert.Same(_notFound, (await Parse("3").EnsureAsync(IsFree, _notFound)).Error);
        Assert.Equal("TAKEN 3", (await Parse("3").EnsureAsync(IsFree, id => Error.Conflict($"TAKEN {id}", "d"))).Error.Code);
        Assert.Equal("BIG", Parse("12").Ensure(CheckSmall).Error.Code);
        Assert.Equal(5, (await Task.FromResult(Parse("5")).EnsureAsync(CheckSmall)).Value);
        Assert.Same(_notFound, (await Task.FromResult(Parse("3")).EnsureAsync(IsFree, _notFound)).Error);
        Assert.Equal("BIG", (await Task.FromResult(Parse("12")).EnsureAsync(id => Task.FromResult(CheckSmall(id)))).Error.Code);
    }

    [Fact]
    public async Task Tap_sees_the_value_or_the_error_and_passes_the_result_on()
    {
        List<string> seen = [];
        Assert.Equal(5, Parse("5").Tap(n => seen.Add($"value {n}")).TapError(e => seen.Add("never")).Value);
        Assert.False(Parse("x").Tap(_ => seen.Add("never")).TapError(e => seen.Add(e.Code)).IsSuccess);
        Assert.True(Check(true).Tap(() => seen.Add("done")).IsSuccess);
        Assert.False(Check(false).TapError(e => seen.Add(e.Code)).IsSuccess);
        await Task.FromResult(Parse("6")).TapAsync(async n => { await Task.Yield(); seen.Add($"async {n}"); });
        await Task.FromResult(Parse("y")).TapErrorAsync(e => seen.Add($"async {e.Code}"));

        Assert.Equal(["value 5", "NUMBER.INVALID", "done", "USER.NOT_FOUND", "async 6", "async NUMBER.INVALID"], seen);
    }

    [Fact]
    public async Task MatchAsync_ends_a_chain_with_one_await()
    {
        Assert.Equal("#5", await Task.FromResult(Parse("5")).MatchAsync(n => $"#{n}", e => e.Code));
        Assert.Equal("USER.NOT_FOUND", await Task.FromResult(Check(false)).MatchAsync(() => "ok", e => e.Code));
    }

    [Fact]
    public async Task A_value_can_be_dropped()
    {
        Assert.True(Parse("5").WithoutValue().IsSuccess);
        Assert.Equal("NUMBER.INVALID", Parse("x").WithoutValue().Error.Code);
        Assert.Equal("NUMBER.INVALID", (await Task.FromResult(Parse("x")).WithoutValueAsync()).Error.Code);
    }

    [Fact]
    public void Combine_takes_a_collection()
    {
        Result<IReadOnlyList<int>> numbers = Result.Combine(new[] { "1", "2" }.Select(Parse));
        Assert.Equal([1, 2], numbers.Value);

        Result<IReadOnlyList<int>> rejected = Result.Combine(new[] { "1", "a", "b" }.Select(text => text == "1"
            ? Result<int>.Success(1)
            : Error.Validation(text, "Not a number.")));
        Assert.Equal(["a", "b"], ((InvalidError)rejected.Error).Fields.Select(f => f.Field));

        Assert.True(Result.Combine(new[] { true, true }.Select(Check)).IsSuccess);
        Assert.Same(_notFound, Result.Combine(new[] { true, false }.Select(Check)).Error);
        Assert.Empty(Result.Combine(Enumerable.Empty<Result<int>>()).Value);
    }

    [Fact]
    public async Task A_value_that_may_be_null_becomes_a_result()
    {
        string? name = null;
        int? age = 4;
        Assert.Same(_notFound, name.ToResult(_notFound).Error);
        Assert.Equal("Ada", "Ada".ToResult(_notFound).Value);
        Assert.Equal(4, age.ToResult(_notFound).Value);
        Assert.Same(_notFound, ((int?)null).ToResult(_notFound).Error);
        Assert.Same(_notFound, (await Task.FromResult<string?>(null).ToResultAsync(_notFound)).Error);
        Assert.Equal(4, (await Task.FromResult(age).ToResultAsync(_notFound)).Value);
    }

    // The value may be personal data, and the message ends up in logs.
    [Fact]
    public void Reading_the_error_of_a_success_names_the_type_of_its_value_only()
    {
        var success = Assert.Throws<InvalidOperationException>(() => Parse("42").Error);
        Assert.Contains("System.Int32", success.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("42", success.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_asynchronous_tap_is_awaited()
    {
        List<string> log = [];
        async Task Note(string text)
        {
            await Task.Yield();
            log.Add(text);
        }

        await Check(true).TapAsync(() => Note("sync"));
        await Task.FromResult(Check(true)).TapAsync(async () => await Note("task"));
        await Parse("x").TapErrorAsync(e => Note(e.Code));
        await Task.FromResult(Check(false)).TapErrorAsync(e => Note(e.Code));
        await Parse("5").TapAsync(v => Note($"value {v}"));
        await Task.FromResult(Parse("y")).TapErrorAsync(async e => await Note("task " + e.Code));

        Assert.Equal(["sync", "task", "NUMBER.INVALID", "USER.NOT_FOUND", "value 5", "task NUMBER.INVALID"], log);
    }

    [Fact]
    public async Task A_result_without_a_value_maps_and_ensures_asynchronously()
    {
        Assert.Equal(5, (await Check(true).MapAsync(() => Task.FromResult(5))).Value);
        Assert.Equal(6, (await Task.FromResult(Check(true)).MapAsync(() => 6)).Value);
        Assert.Equal(_notFound, (await Task.FromResult(Check(false)).MapAsync(() => Task.FromResult(7))).Error);
        Assert.True((await Check(true).EnsureAsync(() => Task.FromResult(true), _notFound)).IsSuccess);
        Assert.Equal(_notFound, (await Task.FromResult(Check(true)).EnsureAsync(() => false, _notFound)).Error);
        Assert.Equal(_notFound, (await Task.FromResult(Check(true)).EnsureAsync(() => Task.FromResult(false), _notFound)).Error);
    }

    [Fact]
    public void Ensure_and_Combine_allocate_nothing_for_successes()
    {
        Result<int> five = 5;
        Func<int, bool> positive = value => value > 0;
        Func<int, int, int> add = (a, b) => a + b;
        _ = five.Ensure(positive, _notFound);
        _ = Result.Combine(five, five, add);

        long before = GC.GetAllocatedBytesForCurrentThread();
        _ = five.Ensure(positive, _notFound);
        _ = Result.Combine(five, five, add);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
