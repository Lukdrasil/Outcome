using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using static Lukdrasil.Outcome.Tests.TestApp;

namespace Lukdrasil.Outcome.Tests;

public sealed class MappingTests
{
    [Fact]
    public async Task A_status_for_a_base_type_covers_derived_errors_unless_they_have_their_own()
    {
        static void Application(ErrorMappingOptions o) => o.MapStatus<QuotaExceeded>(402).MapStatus<RateLimitError>(420);
        static void Map(WebApplication app)
        {
            app.MapGet("/base", Result () => Error.RateLimited("C", "d"));
            app.MapGet("/derived", Result () => new QuotaExceeded(1));
        }

        Assert.Equal(420, (int)(await Send(Map, "/base", application: Application)).Status);
        Assert.Equal(402, (int)(await Send(Map, "/derived", application: Application)).Status);
        Assert.Equal(420, (int)(await Get(Result () => new QuotaExceeded(1), o => o.MapStatus<RateLimitError>(420))).Status);
    }

    [Fact]
    public async Task A_status_code_can_be_changed()
    {
        var answer = await Get(Result<User> () => Error.Validation("name", "Required."), o => o.MapStatus<InvalidError>(422));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.Status);
    }

    [Fact]
    public async Task A_nested_group_overrides_its_parent_and_falls_back_to_it()
    {
        static void Map(WebApplication app)
        {
            RouteGroupBuilder root = app.MapGroup("").WithErrorMapping(o => o.OnError<Error>(e => TypedResults.Text($"root {e.Code}")));
            RouteGroupBuilder module = root.MapGroup("").WithErrorMapping(
                o => o.OnError<Error>(e => e.Code == "MINE" ? TypedResults.Text("module") : null));
            module.MapGet("/x/{code}", Result<User> (string code) => Error.Failure(code, "d"));
        }

        Assert.Equal("module", (await Send(Map, "/x/MINE")).Body);
        Assert.Equal("root OTHER", (await Send(Map, "/x/OTHER")).Body);
    }

    [Fact]
    public async Task The_most_derived_error_type_is_asked_first_whatever_the_order()
    {
        var answer = await Get(Result () => new QuotaExceeded(5), o => o
            .OnError<Error>(_ => TypedResults.Text("general"))
            .OnError<QuotaExceeded>(_ => TypedResults.Text("replaced"))
            .OnError<QuotaExceeded>(_ => TypedResults.Text("specific")));

        Assert.Equal("specific", answer.Body);
    }

    [Fact]
    public async Task A_problem_can_be_changed_and_the_most_derived_type_has_the_last_word()
    {
        var answer = await Get(Result () => new QuotaExceeded(5), o => o
            .CustomizeProblem<QuotaExceeded>((e, problem) => { problem.Extensions["limit"] = e.Limit; problem.Title = "type"; })
            .CustomizeProblem<Error>((_, problem) => { problem.Extensions["docs"] = "/docs"; problem.Title = "kind"; }));

        Assert.Equal(HttpStatusCode.TooManyRequests, answer.Status);
        Assert.Equal(5, Json(answer.Body).GetProperty("limit").GetInt32());
        Assert.Equal("/docs", Json(answer.Body).GetProperty("docs").GetString());
        Assert.Equal("type", Json(answer.Body).GetProperty("title").GetString());
        Assert.Contains(answer.Log.Lines, l => l.StartsWith("Debug: Answered 429 for error QUOTA.EXCEEDED: QuotaExceeded {", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_error_mapped_to_a_server_error_stays_inside()
    {
        var answer = await Get(Result () => Error.Validation("name", "field secret").With("host", "db01"), o => o
            .MapStatus<InvalidError>(502)
            .CustomizeProblem<Error>((_, problem) => { problem.Extensions["docs"] = "/docs"; }));

        Assert.Equal(HttpStatusCode.BadGateway, answer.Status);
        Assert.Equal(["type", "title", "status", "docs"], Json(answer.Body).EnumerateObject().Select(p => p.Name));
        Assert.Contains(answer.Log.Lines, l => l.StartsWith("Error: Answered 502", StringComparison.Ordinal)
            && l.Contains("field secret", StringComparison.Ordinal) && l.Contains("db01", StringComparison.Ordinal));
    }

    // OpenAPI and the log know the status before anything is written.
    [Fact]
    public async Task Only_the_mapping_and_the_error_type_decide_the_status()
    {
        var changed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Get(Result () => UserNotFound, o => o.CustomizeProblem<Error>((_, problem) => problem.Status = 409)));
        Assert.Contains("MapStatus", changed.Message, StringComparison.Ordinal);
        Assert.Contains("USER.NOT_FOUND", changed.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Get(Result () => new WritesStatus()));
    }

    // The response had the member twice. errorCodes was let through when the error had codes of its own.
    [Fact]
    public async Task Data_cannot_take_the_name_of_a_member_of_the_problem()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Get(Result () => UserNotFound, o => o.CustomizeProblem<Error>((_, problem) => problem.Extensions["status"] = "gone")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Get(Result () => Error.Validation([new("name", "Required.", "NAME.REQUIRED")]),
            o => o.CustomizeProblem<Error>((_, problem) => problem.Extensions["errorCodes"] = "mine")));
    }

    [Fact]
    public async Task An_error_defines_its_status_and_data()
    {
        var answer = await Get(Result () => new Discontinued("lamp-2"));

        Assert.Equal(HttpStatusCode.Gone, answer.Status);
        Assert.Equal("lamp-2", Json(answer.Body).GetProperty("replacement").GetString());
        Assert.Equal("No longer sold.", Json(answer.Body).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Gone, (await Get(Result () => new Recalled())).Status);

        var down = await Get(Result () => new BankDown("bank01"));
        Assert.Equal(HttpStatusCode.BadGateway, down.Status);
        Assert.DoesNotContain("bank01", down.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stated_status_is_stronger_than_a_mapping_of_the_kind_and_weaker_than_one_of_the_type()
    {
        static Result Handler() => new Discontinued("lamp-2");

        Assert.Equal(HttpStatusCode.Gone, (await Get(Handler, o => o.MapStatus<NotFoundError>(418).MapStatus<Error>(400))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Handler, o => o.MapStatus<Discontinued>(404))).Status);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(app => app.MapGet("/x", Handler), application: o => o.MapStatus<Discontinued>(404))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => new Recalled(), o => o.MapStatus<Discontinued>(404))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(app => app.MapGet("/x", Result () => new Recalled())
            .WithErrorMapping(o => o.MapStatus<NotFoundError>(400)), application: o => o.MapStatus<Discontinued>(404))).Status);
    }

    // The built-in status of a sub-case won over a mapping of its kind.
    [Fact]
    public async Task A_mapping_of_a_kind_covers_its_built_in_sub_cases()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Get(Result () => Error.Locked("L", "l"), o => o.MapStatus<ConflictError>(400))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Get(Result () => Error.Unprocessable("U", "u"), o => o.MapStatus<InvalidError>(400))).Status);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await Send(app => app.MapGet("/x", Result () => Error.Upstream("U", "u")), application: o => o.MapStatus<UnavailableError>(503))).Status);
        Assert.Equal(418, (int)(await Get(Result () => UserNotFound, o => o.MapStatus<Error>(418))).Status);
    }

    [Fact]
    public async Task A_mapping_of_the_very_type_wins_over_a_closer_one_of_its_kind()
    {
        static void Map(WebApplication app) => app.MapGet("/x", Result () => new QuotaExceeded(5))
            .WithErrorMapping(o => o.MapStatus<RateLimitError>(420).OnError<Error>(e => e.Code == "OTHER" ? TypedResults.Ok() : null));
        static void Handle(WebApplication app) => app.MapGet("/x", Result () => new QuotaExceeded(5))
            .WithErrorMapping(o => o.OnError<RateLimitError>(_ => TypedResults.Text("kind")));
        static void Customize(WebApplication app) => app.MapGet("/x", Result () => new QuotaExceeded(5))
            .WithErrorMapping(o => o.CustomizeProblem<RateLimitError>((_, problem) => problem.Title = "kind"));

        Assert.Equal(HttpStatusCode.PaymentRequired, (await Send(Map, application: o => o.MapStatus<QuotaExceeded>(402))).Status);
        Assert.Equal("type", (await Send(Handle, application: o => o.OnError<QuotaExceeded>(_ => TypedResults.Text("type")))).Body);
        Assert.Equal("type", Json((await Send(Customize, application: o => o.CustomizeProblem<QuotaExceeded>((_, problem) => problem.Title = "type"))).Body)
            .GetProperty("title").GetString());
    }

    // It ended with a stack overflow, which takes the whole process down.
    [Fact]
    public async Task A_handler_can_answer_with_another_error_and_is_not_asked_again()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => UserNotFound, o => o.OnError<Error>(e => e))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => UserNotFound, o => o.OnError<Error>(e => Result.Failure(e)))).Status);

        var translated = await Get(Result () => new QuotaExceeded(5), o => o
            .MapStatus<ConflictError>(418)
            .OnError<Error>(_ => TypedResults.Text("never"))
            .OnError<QuotaExceeded>(e => Error.Conflict("TRANSLATED", "d").With("limit", e.Limit)));
        Assert.Equal(418, (int)translated.Status);
        Assert.Equal("TRANSLATED", Json(translated.Body).GetProperty("title").GetString());
        Assert.Equal(5, Json(translated.Body).GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task A_handler_that_passes_the_error_on_is_asked_once()
    {
        int calls = 0;
        var answer = await Get(Result () => UserNotFound, o => o.OnError<NotFoundError>(_ => { calls++; return null; }));

        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task The_application_sets_the_default_and_a_group_overrides_it()
    {
        static void Application(ErrorMappingOptions o) => o
            .MapStatus<NotFoundError>(410)
            .OnError<QuotaExceeded>(e => TypedResults.Conflict(e.Limit));
        static void Map(WebApplication app)
        {
            app.MapGet("/app", Result () => UserNotFound);
            app.MapGet("/group", Result () => UserNotFound).WithErrorMapping(o => o.MapStatus<NotFoundError>(404));
            app.MapGet("/quota", Result () => new QuotaExceeded(7));
        }

        Assert.Equal(HttpStatusCode.Gone, (await Send(Map, "/app", application: Application)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/group", application: Application)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Map, "/quota", application: Application)).Status);
    }

    // A problem went out with 200, and 99 broke the response.
    [Fact]
    public void A_status_outside_400_to_599_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorMappingOptions().MapStatus<NotFoundError>(200));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorMappingOptions().MapStatus<NotFoundError>(600));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorStatusAttribute(99));
        Assert.Equal(599, new ErrorStatusAttribute(599).StatusCode);
    }
}
