using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using static Lukdrasil.Outcome.AspNetCore.Tests.TestApp;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

public sealed class AnswerTests
{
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

    // The library writes a value itself. It must answer as Ok<T> does.
    [Fact]
    public async Task A_value_is_written_as_Ok_writes_it()
    {
        await Same<User>(new User(1, "\u00C5da <b>"));
        await Same<Animal>(new Dog("Rex", true));
        await Same<Shape>(new Circle(2));
        await Same<object>(new User(2, "Bo"));
        await Same<int>(5);
        await Same<IReadOnlyList<int>>([1, 2]);

        static async Task Same<T>(T value)
        {
            Assert.Equal(await Write(TypedResults.Ok(value)), await Write(Result<T>.Success(value).ToHttpResult()));
        }

        static async Task<(int, string?, string)> Write(IResult result)
        {
            DefaultHttpContext context = new() { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
            using MemoryStream body = new();
            context.Response.Body = body;
            await result.ExecuteAsync(context);
            return (context.Response.StatusCode, context.Response.ContentType, System.Text.Encoding.UTF8.GetString(body.ToArray()));
        }
    }

    public record Animal(string Name);

    public sealed record Dog(string Name, bool Barks) : Animal(Name);


    [Fact]
    public async Task No_value_is_204()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Get(() => Result.Success())).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Get(() => Result<Unit>.Success(default))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(Result () => UserNotFound)).Status);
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
            return id > 0 ? TypedResults.Created($"/users/{id}", new User(id, "Ada")) : UserNotFound;
        }

        static void Map(IEndpointRouteBuilder app) => app.MapPost("/x/{id}", Create);

        Assert.Equal(HttpStatusCode.Created, (await Send(Map, "/x/1", HttpMethod.Post)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/x/0", HttpMethod.Post)).Status);
    }

    // Bug 6: the code and the description of the error never reached the response.
    [Fact]
    public async Task A_client_error_carries_code_and_description()
    {
        var answer = await Get(Result<User> () => UserNotFound);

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

    // The application's mapping serves every endpoint without one of its own, so many threads answer through it at once.
    [Fact]
    public async Task Many_threads_answer_different_errors_through_the_application_mapping()
    {
        IServiceProvider services = new ServiceCollection().AddLogging()
            .Configure<ErrorMappingOptions>(o => o.MapStatus<QuotaExceeded>(402).MapStatus<ConflictError>(418))
            .BuildServiceProvider();
        (Error Error, int Status)[] cases =
        [
            (UserNotFound, 404), (Error.Conflict("C", "d"), 418), (Error.Invalid("C", "d"), 400), (new QuotaExceeded(1), 402),
            (new OtherTenant("acme"), 404), (Error.Failure("C", "d"), 500),
        ];

        int[][] statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(async () =>
        {
            int[] answered = new int[600];
            for (int i = 0; i < answered.Length; i++)
            {
                Result result = cases[(i + thread) % cases.Length].Error;
                DefaultHttpContext context = new() { RequestServices = services };
                context.Response.Body = Stream.Null;
                await result.ToHttpResult().ExecuteAsync(context);
                answered[i] = context.Response.StatusCode;
            }

            return answered;
        })));

        for (int thread = 0; thread < statuses.Length; thread++)
        {
            Assert.Equal(statuses[thread].Select((_, i) => cases[(i + thread) % cases.Length].Status), statuses[thread]);
        }
    }

    [Fact]
    public async Task The_data_of_an_error_reaches_the_client_but_not_from_a_server_error()
    {
        Assert.Equal(10, Json((await Get(Result () => UserNotFound.With("limit", 10))).Body).GetProperty("limit").GetInt32());
        Assert.DoesNotContain("db01", (await Get(Result () => Error.Failure("C", "d").With("host", "db01"))).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Created_at_answers_201_with_the_address()
    {
        static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/now", () => Result.Success(new User(1, "Ada")).CreatedAt(u => $"/users/{u.Id}"));
            app.MapGet("/later", () => Task.FromResult(Result.Success(new User(2, "Bob"))).CreatedAtAsync(u => $"/users/{u.Id}"));
            app.MapGet("/failed", () => ((Result<User>)UserNotFound).CreatedAt(u => $"/users/{u.Id}"));
        }

        Assert.Equal((HttpStatusCode.Created, """{"id":1,"name":"Ada"}"""), await StatusAndBody(Map, "/now"));
        Assert.Equal((HttpStatusCode.Created, """{"id":2,"name":"Bob"}"""), await StatusAndBody(Map, "/later"));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/failed")).Status);

        static async Task<(HttpStatusCode, string)> StatusAndBody(Action<IEndpointRouteBuilder> map, string url)
        {
            var answer = await Send(map, url);
            return (answer.Status, answer.Body);
        }
    }

    // Bugs 8 and 9: validation crashed or answered status 0, and lost the name of the field.
    [Fact]
    public async Task A_validation_error_names_the_fields()
    {
        var answer = await Get(Result<User> () => Error.Validation(
            [new("name", "Required.", "NAME.REQUIRED"), new("name", "Too short."), new("age", "Must be positive."),
             new("email", "Required."), new("email", "Taken.", "EMAIL.TAKEN")]));

        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        JsonElement body = Json(answer.Body);
        Assert.Equal(["Required.", "Too short."], body.GetProperty("errors").GetProperty("name").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Must be positive.", body.GetProperty("errors").GetProperty("age")[0].GetString());

        // One code per message, so a client can tell which message a code belongs to.
        JsonElement codes = body.GetProperty("errorCodes");
        Assert.Equal(["NAME.REQUIRED", null], codes.GetProperty("name").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal([null, "EMAIL.TAKEN"], codes.GetProperty("email").EnumerateArray().Select(e => e.GetString()));
        Assert.False(codes.TryGetProperty("age", out _));
    }

    [Fact]
    public async Task A_validation_error_without_codes_has_no_error_codes()
    {
        var answer = await Get(Result<User> () => Error.Validation([new("name", "Required."), new("age", "Must be positive.")]));

        Assert.False(Json(answer.Body).TryGetProperty("errorCodes", out _));
    }

    [Fact]
    public async Task A_handler_that_returns_IResult_can_return_either()
    {
        var answer = await Get(IResult () => UserNotFound.ToHttpResult(), o => o.MapStatus<NotFoundError>(410));
        Assert.Equal(HttpStatusCode.Gone, answer.Status);

        Assert.Equal("5", (await Send(app => app.MapGet("/x", IResult () => Result.Success(5).ToHttpResult()))).Body);
    }

    // One such endpoint broke every request of the application.
    [Fact]
    public async Task A_handler_can_return_an_error_itself()
    {
        static void Map(IEndpointRouteBuilder app)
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
    public void An_error_stays_an_error_in_a_result_of_any_response()
    {
        Result<IResult> response = Error.Conflict("C", "d");
        Result<object> anything = Error.Conflict("C", "d");

        Assert.False(response.IsSuccess);
        Assert.False(anything.IsSuccess);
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
        static void Map(IEndpointRouteBuilder app) => app.MapControllers();

        Assert.Equal("""{"id":1,"name":"Ada"}""", (await Send(Map, "/mvc/1")).Body);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Map, "/mvc/0")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Map, "/mvc/error")).Status);
    }
}
