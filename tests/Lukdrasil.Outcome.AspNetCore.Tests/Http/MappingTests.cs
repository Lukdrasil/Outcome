using System.Globalization;
using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using static Lukdrasil.Outcome.AspNetCore.Tests.TestApp;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

public sealed class MappingTests
{
    [Fact]
    public async Task A_status_for_a_base_type_covers_derived_errors_unless_they_have_their_own()
    {
        static void Application(ErrorMappingOptions o) => o.MapStatus<QuotaExceeded>(402).MapStatus<RateLimitError>(420);
        static void Map(IEndpointRouteBuilder app)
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
        static void Map(IEndpointRouteBuilder app)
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
        await Assert.ThrowsAsync<InvalidOperationException>(() => Get(Result () => new WritesTitle()));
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
    public async Task An_error_writes_its_details_without_naming_a_problem()
    {
        var answer = await Get(Result () => new Expired("2026-12-31"));

        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal("2026-12-31", Json(answer.Body).GetProperty("until").GetString());
    }

    [Fact]
    public async Task A_server_error_does_not_write_its_details()
    {
        var answer = await Get(Result () => new Expired("2026-12-31"), o => o.MapStatus<Expired>(503));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.Status);
        Assert.DoesNotContain("2026-12-31", answer.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Details_of_an_error_come_after_its_With_data_and_before_a_customization()
    {
        Error expired = new Expired("2026-12-31").With("until", "with");

        var written = await Get(Result () => expired);
        var customized = await Get(Result () => expired, o => o.CustomizeProblem<Expired>((_, problem) => problem.Extensions["until"] = "customized"));

        Assert.Equal("2026-12-31", Json(written.Body).GetProperty("until").GetString());
        Assert.Equal("customized", Json(customized.Body).GetProperty("until").GetString());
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
        static void Map(IEndpointRouteBuilder app) => app.MapGet("/x", Result () => new QuotaExceeded(5))
            .WithErrorMapping(o => o.MapStatus<RateLimitError>(420).OnError<Error>(e => e.Code == "OTHER" ? TypedResults.Ok() : null));
        static void Handle(IEndpointRouteBuilder app) => app.MapGet("/x", Result () => new QuotaExceeded(5))
            .WithErrorMapping(o => o.OnError<RateLimitError>(_ => TypedResults.Text("kind")));
        static void Customize(IEndpointRouteBuilder app) => app.MapGet("/x", Result () => new QuotaExceeded(5))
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
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => UserNotFound, o => o.OnError<Error>(e => e.ToHttpResult()))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => UserNotFound, o => o.OnError<Error>(e => Result.Failure(e).ToHttpResult()))).Status);

        var translated = await Get(Result () => new QuotaExceeded(5), o => o
            .MapStatus<ConflictError>(418)
            .OnError<Error>(_ => TypedResults.Text("never"))
            .OnError<QuotaExceeded>(e => Error.Conflict("TRANSLATED", "d").With("limit", e.Limit).ToHttpResult()));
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
        static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/app", Result () => UserNotFound);
            app.MapGet("/group", Result () => UserNotFound).WithErrorMapping(o => o.MapStatus<NotFoundError>(404));
            app.MapGet("/quota", Result () => new QuotaExceeded(7));
        }

        Assert.Equal(HttpStatusCode.Gone, (await Send(Map, "/app", application: Application)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/group", application: Application)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Map, "/quota", application: Application)).Status);
    }

    [Fact]
    public async Task Outside_an_endpoint_the_mapping_of_the_application_applies()
    {
        DefaultHttpContext context = new()
        {
            RequestServices = new ServiceCollection().AddLogging().Configure<ErrorMappingOptions>(o => o.MapStatus<NotFoundError>(410)).BuildServiceProvider(),
        };

        await UserNotFound.ToHttpResult().ExecuteAsync(context);

        Assert.Equal(HttpStatusCode.Gone, (HttpStatusCode)context.Response.StatusCode);
    }

    // A problem went out with 200, and 99 broke the response.
    [Fact]
    public void A_status_outside_400_to_599_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorMappingOptions().MapStatus<NotFoundError>(200));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorMappingOptions().MapStatus<NotFoundError>(600));
        Assert.Equal(599, new ErrorStatusAttribute(599).StatusCode);
    }

    // The attribute threw from its constructor, so reflection reported a CustomAttributeFormatException that named neither.
    [Fact]
    public async Task A_stated_status_outside_400_to_599_names_the_type()
    {
        var wrong = await Assert.ThrowsAsync<InvalidOperationException>(() => Get(Result () => new WrongStatus()));

        Assert.Contains(nameof(WrongStatus), wrong.Message, StringComparison.Ordinal);
        Assert.Contains("99", wrong.Message, StringComparison.Ordinal);
    }

    public sealed record Precedence(
        string Rule, Func<Error> Error, Action<RouteHandlerBuilder> Announce, int Status,
        Action<ErrorMappingOptions>? Application = null, Action<ErrorMappingOptions>? Group = null, Action<ErrorMappingOptions>? Endpoint = null)
    {
        public override string ToString() => Rule;
    }

    public static readonly TheoryData<Precedence> PrecedenceRules =
    [
        new("built-in status", () => UserNotFound, b => b.ProducesError<NotFoundError>(), 404),
        new("the application sets the default", () => UserNotFound, b => b.ProducesError<NotFoundError>(), 410,
            Application: o => o.MapStatus<NotFoundError>(410)),
        new("a group beats the application", () => UserNotFound, b => b.ProducesError<NotFoundError>(), 409,
            Application: o => o.MapStatus<NotFoundError>(410), Group: o => o.MapStatus<NotFoundError>(409)),
        new("the endpoint beats its group", () => UserNotFound, b => b.ProducesError<NotFoundError>(), 422,
            Group: o => o.MapStatus<NotFoundError>(409), Endpoint: o => o.MapStatus<NotFoundError>(422)),
        new("the later call wins", () => UserNotFound, b => b.ProducesError<NotFoundError>(), 422,
            Group: o => o.MapStatus<NotFoundError>(409).MapStatus<NotFoundError>(422)),
        new("the most derived kind wins", () => new QuotaExceeded(1), b => b.ProducesError<QuotaExceeded>(), 420,
            Group: o => o.MapStatus<RateLimitError>(420).MapStatus<Error>(400)),
        new("the very type on any level beats a kind closer by", () => new Discontinued("desk"), b => b.ProducesError<Discontinued>(), 451,
            Application: o => o.MapStatus<Discontinued>(451), Endpoint: o => o.MapStatus<NotFoundError>(409)),
        new("a stated status beats a rule for its kind", () => new Discontinued("desk"), b => b.ProducesError<Discontinued>(), 410,
            Endpoint: o => o.MapStatus<NotFoundError>(409)),
        new("a rule up to the stated type beats the stated status", () => new Recalled(), b => b.ProducesError<Recalled>(), 451,
            Application: o => o.MapStatus<Discontinued>(451)),
        new("a kind covers its built-in sub-cases", () => Error.Locked("L", "d"), b => b.ProducesError<LockedError>(), 400,
            Group: o => o.MapStatus<ConflictError>(400)),
    ];

    // The rules are written once now, but read for the response and for OpenAPI at different times.
    [Theory]
    [MemberData(nameof(PrecedenceRules))]
    public async Task The_strongest_rule_decides_and_OpenAPI_announces_the_same(Precedence rule)
    {
        void Map(IEndpointRouteBuilder app)
        {
            RouteGroupBuilder group = app.MapGroup("");
            if (rule.Group is not null)
            {
                group.WithErrorMapping(rule.Group);
            }

            RouteHandlerBuilder endpoint = group.MapGet("/x", Result () => rule.Error());
            if (rule.Endpoint is not null)
            {
                endpoint.WithErrorMapping(rule.Endpoint);
            }

            rule.Announce(endpoint);
        }

        var answer = await Send(Map, application: rule.Application);
        var openApi = await Send(Map, "/openapi/v1.json", application: rule.Application);

        Assert.Equal(rule.Status, (int)answer.Status);
        JsonElement responses = Json(openApi.Body).GetProperty("paths").GetProperty("/x").GetProperty("get").GetProperty("responses");
        Assert.Equal(["204", rule.Status.ToString(CultureInfo.InvariantCulture), "default"], responses.EnumerateObject().Select(p => p.Name).Order());
    }

    // The precedence table has one group. The response and OpenAPI read the levels from two factories.
    [Fact]
    public async Task An_inner_group_beats_its_outer_group_and_OpenAPI_announces_the_same()
    {
        static void Map(IEndpointRouteBuilder app)
        {
            RouteGroupBuilder outer = app.MapGroup("").WithErrorMapping(o => o.MapStatus<NotFoundError>(409)).ProducesError<NotFoundError>();
            outer.MapGroup("").WithErrorMapping(o => o.MapStatus<NotFoundError>(410)).MapGet("/x", Result () => UserNotFound);
        }

        var answer = await Send(Map);
        var openApi = await Send(Map, "/openapi/v1.json");

        Assert.Equal(HttpStatusCode.Gone, answer.Status);
        JsonElement responses = Json(openApi.Body).GetProperty("paths").GetProperty("/x").GetProperty("get").GetProperty("responses");
        Assert.Equal(["204", "410", "default"], responses.EnumerateObject().Select(p => p.Name).Order());
    }
}
