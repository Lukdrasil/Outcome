using System.Net;

using Microsoft.AspNetCore.Http;

using static Lukdrasil.Outcome.AspNetCore.Tests.TestApp;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

public sealed class PublicErrorTests
{
    [Fact]
    public async Task A_public_error_replaces_the_original_everywhere_but_in_the_log()
    {
        var answer = await Get(Result () => new OtherTenant("acme"), o => o
            .MapStatus<NotFoundError>(410)
            .CustomizeProblem<Error>((e, problem) => problem.Extensions["seen"] = e.Description));

        Assert.Equal(HttpStatusCode.Gone, answer.Status);
        Assert.Equal("ORDER.NOT_FOUND", Json(answer.Body).GetProperty("title").GetString());
        Assert.DoesNotContain("acme", answer.Body, StringComparison.Ordinal);
        Assert.Contains(answer.Log.Lines, l => l.StartsWith("Information: Answered 410 for error ORDER.OTHER_TENANT", StringComparison.Ordinal) && l.Contains("acme", StringComparison.Ordinal));
        Assert.Equal("Public.", Json((await Get(Result () => new Reworded("secret"))).Body).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Only_a_handler_for_the_very_type_sees_an_error_with_a_public_one()
    {
        static Result Handler() => new OtherTenant("acme");

        Assert.Equal("No such order.", (await Get(Handler, o => o.OnError<Error>(e => TypedResults.Text(e.Description)))).Body);
        Assert.Equal("acme", (await Get(Handler, o => o.OnError<OtherTenant>(e => TypedResults.Text(e.Tenant)))).Body);
    }

    // The second call got the original and with it what it hides.
    [Fact]
    public async Task A_public_error_of_the_same_type_is_the_only_one_a_mapping_sees()
    {
        List<string> seen = [];
        await Get(Result () => new Reworded("secret"), o => o
            .OnError<Reworded>(e => { seen.Add(e.Description); return null; })
            .CustomizeProblem<Reworded>((e, _) => seen.Add(e.Description)));

        Assert.Equal(["Public.", "Public."], seen);
    }

    [Fact]
    public async Task Combine_keeps_what_the_only_error_defines()
    {
        Error hidden = new HiddenInput { Fields = [new("a", "secret")] };
        var answer = await Get(Result () => Result.Combine(hidden, Result.Success()));

        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.DoesNotContain("secret", answer.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", (await Get(Result () => Result.Combine(Error.Validation("b", "m"), hidden))).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mapping_of_the_very_type_also_applies_to_an_error_with_a_public_one()
    {
        var answer = await Get(Result () => new OtherTenant("acme"), o => o
            .MapStatus<OtherTenant>(451)
            .CustomizeProblem<OtherTenant>((_, problem) => problem.Extensions["help"] = "/help"));

        Assert.Equal(451, (int)answer.Status);
        Assert.Equal("No such order.", Json(answer.Body).GetProperty("detail").GetString());
        Assert.Equal("/help", Json(answer.Body).GetProperty("help").GetString());
    }

    // The error between the original and the public one took the rules of the public error.
    [Fact]
    public async Task A_mapping_of_an_error_in_the_middle_of_the_chain_applies()
    {
        var answer = await Get(Result () => new StepFailed(new OtherTenant("acme")), o => o.MapStatus<OtherTenant>(410));

        Assert.Equal(HttpStatusCode.Gone, answer.Status);
    }

    [Fact]
    public async Task An_error_hidden_by_a_handler_for_its_public_error_is_in_the_log()
    {
        var answer = await Get(Result () => new OtherTenant("acme"), o => o.OnError<NotFoundError>(_ => TypedResults.Text("gone")));

        Assert.Equal("gone", answer.Body);
        Assert.Contains(answer.Log.Lines, l => l.StartsWith("Information: ", StringComparison.Ordinal) && l.Contains("acme", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_handler_that_answers_an_error_hiding_nothing_leaves_no_log()
    {
        var answer = await Get(Result () => UserNotFound, o => o.OnError<NotFoundError>(_ => TypedResults.Text("gone")));

        Assert.Equal("gone", answer.Body);
        Assert.DoesNotContain(answer.Log.Lines, l => l.Contains("USER.NOT_FOUND", StringComparison.Ordinal));
    }

    // Our own failure was logged at Information when it hid behind a 404, and not at all when a handler answered it.
    [Fact]
    public async Task Our_own_failure_is_logged_as_an_error_however_it_is_answered()
    {
        var hidden = await Get(Result () => new StepFailed(UserNotFound));
        var handled = await Get(Result () => Error.Failure("DB.DOWN", "db01 refused"), o => o.OnError<FailureError>(_ => TypedResults.StatusCode(503)));

        Assert.Equal(HttpStatusCode.NotFound, hidden.Status);
        Assert.Contains(hidden.Log.Lines, l => l.StartsWith("Error: Answered 404 for error USER.NOT_FOUND", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, handled.Status);
        Assert.Contains("Error: A handler answered error DB.DOWN: FailureError { Code = DB.DOWN, Description = db01 refused }", handled.Log.Lines);
    }

    [Fact]
    public async Task A_public_error_that_hides_itself_stays_hidden()
    {
        foreach (Error error in new Error[] { new StepFailed(new OtherTenant("acme")), new StepFailed(new StepFailed(new OtherTenant("acme"))) })
        {
            var answer = await Get(Result () => error);

            Assert.Equal(HttpStatusCode.NotFound, answer.Status);
            Assert.DoesNotContain("acme", answer.Body, StringComparison.Ordinal);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Get(Result () => new Endless(0)));
    }
}
