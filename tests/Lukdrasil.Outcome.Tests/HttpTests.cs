using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome.Tests;

public sealed class HttpTests
{
    public sealed record User(int Id, string Name);

    public sealed record QuotaExceeded(int Limit) : RateLimitError("QUOTA.EXCEEDED", $"At most {Limit}.");

    [ErrorStatus(410)]
    public record Discontinued(string Replacement) : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.")
    {
        protected override void WriteTo(ProblemDetails problem) => problem.Extensions["replacement"] = Replacement;
    }

    public sealed record Recalled() : Discontinued("none");

    [ErrorStatus(502)]
    public sealed record BankDown(string Host) : UnavailableError("BANK.DOWN", "d")
    {
        protected override void WriteTo(ProblemDetails problem) => problem.Extensions["host"] = Host;
    }

    public sealed record OtherTenant(string Tenant) : ForbiddenError("ORDER.OTHER_TENANT", $"Belongs to {Tenant}.")
    {
        protected override Error PublicError => Error.NotFound("ORDER.NOT_FOUND", "No such order.");
    }

    // Its public error is of the same type, so it has a public error as well.
    public sealed record Reworded(string Secret) : ConflictError("C", Secret)
    {
        protected override Error PublicError => this with { Description = "Public.", Secret = "" };
    }

    public sealed record StepFailed(Error Cause) : FailureError(Cause.Code, Cause.Description)
    {
        protected override Error PublicError => Cause;
    }

    public sealed record Endless(int Number) : ConflictError("C", "endless secret")
    {
        protected override Error PublicError => new Endless(Number + 1);
    }

    public sealed record WritesStatus() : ConflictError("C", "d")
    {
        protected override void WriteTo(ProblemDetails problem) => problem.Status = 418;
    }

    public sealed record HiddenInput() : InvalidError("INPUT.HIDDEN", "d")
    {
        protected override Error PublicError => Error.NotFound("ORDER.NOT_FOUND", "No such order.");
    }

    [JsonPolymorphic, JsonDerivedType(typeof(Circle), "circle")]
    public abstract record Shape;

    public sealed record Circle(int Radius) : Shape;

    private static readonly Error _notFound = Error.NotFound("USER.NOT_FOUND", "No such user.");

    private sealed class LogSink : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines) { Lines.Add($"{logLevel}: {formatter(state, exception)}"); }
        }

        public void Dispose() { }
    }

    private static async Task<(HttpStatusCode Status, string Body, LogSink Log)> Send(
        Action<WebApplication> map, string url = "/x", HttpMethod? method = null, Action<ErrorMappingOptions>? application = null)
    {
        LogSink log = new();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Debug).AddProvider(log);
        builder.Services.AddOpenApi();
        builder.Services.AddControllers().AddApplicationPart(typeof(HttpTests).Assembly);
        if (application is not null)
        {
            builder.Services.Configure(application);
        }

        await using WebApplication app = builder.Build();
        app.MapOpenApi();
        map(app);
        await app.StartAsync();
        using HttpRequestMessage request = new(method ?? HttpMethod.Get, url);
        using HttpResponseMessage response = await app.GetTestClient().SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), log);
    }

    private static Task<(HttpStatusCode Status, string Body, LogSink Log)> Get(Delegate handler, Action<ErrorMappingOptions>? configure = null) =>
        Send(app => (configure is null ? app : (IEndpointRouteBuilder)app.MapGroup("").WithErrorMapping(configure)).MapGet("/x", handler));

    private static JsonElement Json(string body) => JsonSerializer.Deserialize<JsonElement>(body);

    // Bug 5: Success(value) answered 200 with an empty body.
    [Fact]
    public async Task A_value_is_200_with_the_value_as_body()
    {
        var answer = await Get(async Task<Result<User>> () => { await Task.Yield(); return new User(1, "Ada"); });

        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("""{"id":1,"name":"Ada"}""", answer.Body);
    }

    [Fact]
    public async Task Every_return_shape_is_mapped()
    {
        Assert.Equal("1", (await Get(() => Result.Success(1))).Body);
        Assert.Equal("2", (await Get(() => Task.FromResult(Result.Success(2)))).Body);
        Assert.Equal("3", (await Get(() => ValueTask.FromResult(Result.Success(3)))).Body);
        Assert.Equal("4", (await Get(() => Result<int>.Success(4))).Body);
        Assert.Equal("\"plain\"", (await Get(() => TypedResults.Ok("plain"))).Body);
    }

    [Fact]
    public async Task The_declared_type_decides_the_json()
    {
        var answer = await Get(() => Result.Success<Shape>(new Circle(2)));

        Assert.Equal("""{"$type":"circle","radius":2}""", answer.Body);
    }

    // There was no mapping for a result without a value.
    [Fact]
    public async Task No_value_is_204()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Get(() => Result.Success())).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Get(() => Result<Unit>.Success(default))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => _notFound)).Status);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Get(Result () => default)).Status);
        // It was 200 with an empty body.
        Assert.Equal(HttpStatusCode.NoContent, (await Get(() => Result<string?>.Success(null))).Status);
    }

    [Fact]
    public async Task A_typed_result_as_value_is_the_response()
    {
        static async Task<Result<Created<User>>> Create(int id)
        {
            await Task.Yield();
            return id > 0 ? TypedResults.Created($"/users/{id}", new User(id, "Ada")) : _notFound;
        }

        static void Map(WebApplication app) => app.MapPost("/x/{id}", Create);

        Assert.Equal(HttpStatusCode.Created, (await Send(Map, "/x/1", HttpMethod.Post)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/x/0", HttpMethod.Post)).Status);
    }

    // Bug 6: the code and the description of the error never reached the response.
    [Fact]
    public async Task A_client_error_carries_code_and_description()
    {
        var answer = await Get(Result<User> () => _notFound);

        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal("USER.NOT_FOUND", Json(answer.Body).GetProperty("title").GetString());
        Assert.Equal("No such user.", Json(answer.Body).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_server_error_is_logged_and_its_description_stays_inside()
    {
        var answer = await Get(Result<User> () => Error.Failure("DB.DOWN", "db01.internal refused"));

        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.DoesNotContain("db01", answer.Body, StringComparison.Ordinal);
        Assert.Contains("Error: Answered 500 for error DB.DOWN: FailureError { Code = DB.DOWN, Description = db01.internal refused }", answer.Log.Lines);
    }

    public static TheoryData<Error, int> Statuses => new()
    {
        { Error.Invalid("C", "d"), 400 },
        { Error.Unauthorized("C", "d"), 401 },
        { Error.Forbidden("C", "d"), 403 },
        { Error.NotFound("C", "d"), 404 },
        { Error.Conflict("C", "d"), 409 },
        { Error.Unprocessable("C", "d"), 422 },
        { Error.Locked("C", "d"), 423 },
        { Error.RateLimited("C", "d"), 429 },
        { Error.Failure("C", "d"), 500 },
        { Error.Upstream("C", "d"), 502 },
        { Error.Unavailable("C", "d"), 503 },
        { new QuotaExceeded(1), 429 },
    };

    // Bug 4: State.Invalid threw NotSupportedException. Every error needs an answer.
    [Theory]
    [MemberData(nameof(Statuses), DisableDiscoveryEnumeration = true)]
    public async Task Every_error_has_a_status(Error error, int status)
    {
        var answer = await Get(Result<User> () => error);

        Assert.Equal(status, (int)answer.Status);
        Assert.Equal(status, Json(answer.Body).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task The_data_of_an_error_reaches_the_client_but_not_from_a_server_error()
    {
        Assert.Equal(10, Json((await Get(Result () => _notFound.With("limit", 10))).Body).GetProperty("limit").GetInt32());
        Assert.DoesNotContain("db01", (await Get(Result () => Error.Failure("C", "d").With("host", "db01"))).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Created_at_answers_201_with_the_address()
    {
        static void Map(WebApplication app)
        {
            app.MapGet("/now", () => Result.Success(new User(1, "Ada")).CreatedAt(u => $"/users/{u.Id}"));
            app.MapGet("/later", () => Task.FromResult(Result.Success(new User(2, "Bob"))).CreatedAtAsync(u => $"/users/{u.Id}"));
            app.MapGet("/failed", () => ((Result<User>)_notFound).CreatedAt(u => $"/users/{u.Id}"));
        }

        Assert.Equal((HttpStatusCode.Created, """{"id":1,"name":"Ada"}"""), await StatusAndBody(Map, "/now"));
        Assert.Equal((HttpStatusCode.Created, """{"id":2,"name":"Bob"}"""), await StatusAndBody(Map, "/later"));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/failed")).Status);

        static async Task<(HttpStatusCode, string)> StatusAndBody(Action<WebApplication> map, string url)
        {
            var answer = await Send(map, url);
            return (answer.Status, answer.Body);
        }
    }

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

    // Bugs 8 and 9: validation crashed or answered status 0, and lost the name of the field.
    [Fact]
    public async Task A_validation_error_names_the_fields()
    {
        var answer = await Get(Result<User> () => Error.Validation(
            [new("name", "Required.", "NAME.REQUIRED"), new("name", "Too short."), new("age", "Must be positive.")]));

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        JsonElement body = Json(answer.Body);
        Assert.Equal(["Required.", "Too short."], body.GetProperty("errors").GetProperty("name").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Must be positive.", body.GetProperty("errors").GetProperty("age")[0].GetString());
        Assert.Equal("NAME.REQUIRED", body.GetProperty("errorCodes").GetProperty("name")[0].GetString());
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
            () => Get(Result () => _notFound, o => o.CustomizeProblem<Error>((_, problem) => problem.Status = 409)));
        Assert.Contains("MapStatus", changed.Message, StringComparison.Ordinal);
        Assert.Contains("USER.NOT_FOUND", changed.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Get(Result () => new WritesStatus()));
    }

    // The response had the member twice.
    [Fact]
    public async Task Data_cannot_take_the_name_of_a_member_of_the_problem() =>
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Get(Result () => _notFound, o => o.CustomizeProblem<Error>((_, problem) => problem.Extensions["status"] = "gone")));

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
    }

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

    // It ended with a stack overflow, which takes the whole process down.
    [Fact]
    public async Task A_handler_can_answer_with_another_error_and_is_not_asked_again()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => _notFound, o => o.OnError<Error>(e => e))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => _notFound, o => o.OnError<Error>(e => Result.Failure(e)))).Status);

        var translated = await Get(Result () => new QuotaExceeded(5), o => o
            .MapStatus<ConflictError>(418)
            .OnError<Error>(_ => TypedResults.Text("never"))
            .OnError<QuotaExceeded>(e => Error.Conflict("TRANSLATED", "d").With("limit", e.Limit)));
        Assert.Equal(418, (int)translated.Status);
        Assert.Equal("TRANSLATED", Json(translated.Body).GetProperty("title").GetString());
        Assert.Equal(5, Json(translated.Body).GetProperty("limit").GetInt32());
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
    public async Task A_handler_that_passes_the_error_on_is_asked_once()
    {
        int calls = 0;
        var answer = await Get(Result () => _notFound, o => o.OnError<NotFoundError>(_ => { calls++; return null; }));

        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal(1, calls);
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

    [Fact]
    public async Task An_error_hidden_by_a_handler_for_its_public_error_is_in_the_log()
    {
        var answer = await Get(Result () => new OtherTenant("acme"), o => o.OnError<NotFoundError>(_ => TypedResults.Text("gone")));

        Assert.Equal("gone", answer.Body);
        Assert.Contains(answer.Log.Lines, l => l.StartsWith("Information: ", StringComparison.Ordinal) && l.Contains("acme", StringComparison.Ordinal));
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

    [Fact]
    public async Task The_application_sets_the_default_and_a_group_overrides_it()
    {
        static void Application(ErrorMappingOptions o) => o
            .MapStatus<NotFoundError>(410)
            .OnError<QuotaExceeded>(e => TypedResults.Conflict(e.Limit));
        static void Map(WebApplication app)
        {
            app.MapGet("/app", Result () => _notFound);
            app.MapGet("/group", Result () => _notFound).WithErrorMapping(o => o.MapStatus<NotFoundError>(404));
            app.MapGet("/quota", Result () => new QuotaExceeded(7));
        }

        Assert.Equal(HttpStatusCode.Gone, (await Send(Map, "/app", application: Application)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/group", application: Application)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Map, "/quota", application: Application)).Status);
    }

    [Fact]
    public async Task OpenApi_lists_the_announced_errors_with_the_mapped_status()
    {
        var answer = await Send(app => app.MapGroup("").WithErrorMapping(o => o.MapStatus<InvalidError>(422)).ProducesError<NotFoundError>()
            .MapGet("/x", Result () => Result.Success())
                .ProducesError<InvalidError>().ProducesError<UnprocessableError>().ProducesError<QuotaExceeded>().ProducesError<Discontinued>(), "/openapi/v1.json");

        JsonElement responses = Json(answer.Body).GetProperty("paths").GetProperty("/x").GetProperty("get").GetProperty("responses");
        Assert.Equal(["204", "404", "410", "422", "429", "default"], responses.EnumerateObject().Select(p => p.Name).Order());
        Assert.True(responses.GetProperty("422").GetProperty("content").TryGetProperty("application/problem+json", out _));
    }

    [Fact]
    public async Task A_handler_that_returns_IResult_can_return_either()
    {
        var answer = await Get(IResult () => _notFound, o => o.MapStatus<NotFoundError>(410));
        Assert.Equal(HttpStatusCode.Gone, answer.Status);

        Assert.Equal("5", (await Send(app => app.MapGet("/x", IResult () => Result.Success(5)))).Body);
    }

    // One such endpoint broke every request of the application.
    [Fact]
    public async Task A_handler_can_return_an_error_itself()
    {
        static void Map(WebApplication app)
        {
            app.MapGet("/ok", () => "ok");
            app.MapGet("/error", () => Error.Conflict("C", "d"));
            app.MapGet("/later", async Task<Error> () => { await Task.Yield(); return new OtherTenant("acme"); });
            app.MapGet("/case", () => new NotFoundError("C", "d"));
        }

        Assert.Equal("ok", (await Send(Map, "/ok")).Body);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Map, "/error")).Status);
        Assert.DoesNotContain("acme", (await Send(Map, "/later")).Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/case")).Status);

        JsonElement paths = Json((await Send(Map, "/openapi/v1.json")).Body).GetProperty("paths");
        foreach (string path in new[] { "/error", "/later", "/case" })
        {
            Assert.Equal(["default"], paths.GetProperty(path).GetProperty("get").GetProperty("responses").EnumerateObject().Select(p => p.Name));
        }
    }

    [Fact]
    public async Task A_filter_sees_the_result_and_can_replace_it()
    {
        var answer = await Send(app => app.MapGet("/x", Result<int> () => 1).AddEndpointFilter(async (context, next) =>
            ((Result<int>)(await next(context))!).Map(value => value + 1)));

        Assert.Equal("2", answer.Body);
    }

    [Fact]
    public async Task An_mvc_action_returns_a_result_too()
    {
        static void Map(WebApplication app) => app.MapControllers();

        Assert.Equal("""{"id":1,"name":"Ada"}""", (await Send(Map, "/mvc/1")).Body);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/mvc/0")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Map, "/mvc/error")).Status);
    }

    [Fact]
    public async Task OpenApi_describes_the_value_not_the_result()
    {
        var answer = await Send(app =>
        {
            RouteGroupBuilder group = app.MapGroup("");
            group.MapGet("/value", Task<Result<User>> () => Task.FromResult(Result.Success(new User(1, "Ada")))).ProducesProblem(404);
            group.MapGet("/void", Result () => Result.Success());
            group.MapGet("/created", Result<Created<User>> () => TypedResults.Created("/", new User(1, "Ada")));
        }, "/openapi/v1.json");

        JsonElement paths = Json(answer.Body).GetProperty("paths");
        string[] Codes(string path) => [.. paths.GetProperty(path).GetProperty("get").GetProperty("responses").EnumerateObject().Select(p => p.Name).Order()];
        string Schema(string path, string code) => paths.GetProperty(path).GetProperty("get").GetProperty("responses").GetProperty(code)
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString()!;

        Assert.Equal(["200", "404", "default"], Codes("/value"));
        Assert.Equal("#/components/schemas/User", Schema("/value", "200"));
        Assert.Equal(["204", "default"], Codes("/void"));
        Assert.Equal(["201", "default"], Codes("/created"));
        Assert.Equal("#/components/schemas/User", Schema("/created", "201"));
        Assert.Equal("#/components/schemas/ProblemDetails", paths.GetProperty("/void").GetProperty("get").GetProperty("responses")
            .GetProperty("default").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.DoesNotContain("Result", answer.Body, StringComparison.Ordinal);
    }
}

public sealed class UsersController : ControllerBase
{
    [HttpGet("/mvc/{id:int}")]
    public Result<HttpTests.User> Find(int id) =>
        id > 0 ? new HttpTests.User(id, "Ada") : Error.NotFound("USER.NOT_FOUND", "No such user.");

    [HttpGet("/mvc/error")]
    public Error Fail() => Error.Conflict("C", "d");
}
