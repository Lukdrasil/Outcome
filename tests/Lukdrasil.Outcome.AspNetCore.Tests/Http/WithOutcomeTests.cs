using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

public sealed class WithOutcomeTests
{
    // The endpoint filter answers through its own code; ToHttpResult() is what it must equal.
    [Fact]
    public async Task The_filter_answers_as_ToHttpResult()
    {
        await Same(() => Result.Success(new User(1, "Ada")), r => r.ToHttpResult());
        await Same(() => Task.FromResult(Result.Success(new User(1, "Ada"))), r => r.Result.ToHttpResult());
        await Same(() => Result.Success<Shape>(new Circle(2)), r => r.ToHttpResult());
        await Same(() => Result.Success<AnswerTests.Animal>(new AnswerTests.Dog("Rex", true)), r => r.ToHttpResult());
        await Same(() => Result.Success(5), r => r.ToHttpResult());
        await Same(Result.Success, r => r.ToHttpResult());
        await Same(() => Result<string?>.Success(null), r => r.ToHttpResult());
        await Same(() => Result.Success(new User(1, "Ada")).CreatedAt(u => $"/users/{u.Id}"), r => r.ToHttpResult());
        await Same(Result<User> () => Error.NotFound("USER.NOT_FOUND", "No such user.").With("id", 1), r => r.ToHttpResult());
        await Same(Result () => Error.Failure("DB.DOWN", "db01 is down.").With("host", "db01"), r => r.ToHttpResult());
        await Same(Result () => default, r => r.ToHttpResult());
        await Same(Result<User> () => Error.Validation([new("name", "Required.", "NAME.REQUIRED"), new("age", "Must be positive.")]), r => r.ToHttpResult());
        await Same(Result () => new OtherTenant("acme"), r => r.ToHttpResult());
        await Same(Error () => new OtherTenant("acme"), e => e.ToHttpResult());
        await Same(() => new Discontinued("v2"), e => e.ToHttpResult());
    }

    [Fact]
    public void Only_an_endpoint_that_returns_a_result_gets_the_filter()
    {
        WebApplication app = WebApplication.CreateBuilder().Build();
        RouteGroupBuilder api = app.MapGroup("").WithOutcome();
        Dictionary<string, int> filters = [];
        ((IEndpointConventionBuilder)api).Finally(endpoint => filters[endpoint.DisplayName!] = endpoint.FilterFactories.Count);
        api.MapGet("/result", () => Result.Success(1));
        api.MapGet("/task", () => Task.FromResult(Result.Success()));
        api.MapGet("/value-task", () => ValueTask.FromResult(Result.Success()));
        api.MapGet("/error", () => new NotFoundError("C", "d"));
        api.MapGet("/text", () => "text");
        api.MapGet("/http-result", IResult () => Result.Success(1).ToHttpResult());
        api.MapGet("/nothing", () => { });

        _ = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).ToList();

        Assert.Equal(
            ["HTTP: GET /error => 1", "HTTP: GET /http-result => 0", "HTTP: GET /nothing => 0", "HTTP: GET /result => 1", "HTTP: GET /task => 1",
             "HTTP: GET /text => 0", "HTTP: GET /value-task => 1"],
            filters.Select(f => $"{f.Key} => {f.Value}").Order());
    }

    [Fact]
    public async Task OpenApi_describes_an_endpoint_with_the_filter_as_one_with_ToHttpResult()
    {
        static Task<Result<User>> Value() => Task.FromResult(Result.Success(new User(1, "Ada")));
        static Result Void() => Result.Success();
        static Result<Created<User>> Created() => TypedResults.Created("/", new User(1, "Ada"));
        static NotFoundError Failed() => new("C", "d");

        var answer = await TestApp.Send(app =>
        {
            app.MapGet("/filter/value", Value).ProducesError<NotFoundError>();
            app.MapGet("/filter/void", Void).ProducesError<InvalidError>();
            app.MapGet("/filter/created", Created);
            app.MapGet("/filter/error", Failed);
            app.MapGet("/adapter/value", async () => (await Value()).ToHttpResult()).ProducesError<NotFoundError>();
            app.MapGet("/adapter/void", () => Void().ToHttpResult()).ProducesError<InvalidError>();
            app.MapGet("/adapter/created", () => Created().ToHttpResult());
            app.MapGet("/adapter/error", () => Failed().ToHttpResult());
        }, "/openapi/v1.json");

        JsonElement paths = TestApp.Json(answer.Body).GetProperty("paths");
        foreach (string path in new[] { "/value", "/void", "/created", "/error" })
        {
            Assert.Equal(Responses("/adapter" + path), Responses("/filter" + path));
        }

        Assert.DoesNotContain("Result", answer.Body, StringComparison.Ordinal);

        string Responses(string path) => paths.GetProperty(path).GetProperty("get").GetProperty("responses").GetRawText();
    }

    // ASP.NET describes the declared type as the body of a 200, unless the type describes itself.
    [Fact]
    public void The_result_as_the_body_is_replaced_by_the_value()
    {
        static Result<User> Find() => new User(1, "Ada");
        Conventions endpoint = new();
        endpoint.WithOutcome();
        RouteEndpointBuilder built = new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0)
        {
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        };
        built.Metadata.Add(((Func<Result<User>>)Find).Method);
        built.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(Result<User>), ["application/json"]));

        endpoint.Apply(built);

        Assert.Equal([(200, typeof(User))], built.Metadata.OfType<IProducesResponseTypeMetadata>().Select(m => (m.StatusCode, m.Type)));
        Assert.Equal(typeof(ProblemDetails), Assert.Single(built.Metadata.OfType<ProducesDefaultResponseTypeAttribute>()).Type);
    }

    private sealed class Conventions : IEndpointConventionBuilder
    {
        private readonly List<Action<EndpointBuilder>> _conventions = [];
        private readonly List<Action<EndpointBuilder>> _finally = [];

        public void Add(Action<EndpointBuilder> convention) => _conventions.Add(convention);

        public void Finally(Action<EndpointBuilder> convention) => _finally.Add(convention);

        public void Apply(EndpointBuilder endpoint) => _conventions.Concat(_finally).ToList().ForEach(convention => convention(endpoint));
    }

    private static async Task Same<TResult>(Func<TResult> handler, Func<TResult, IResult> adapt)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        await using WebApplication app = builder.Build();
        app.MapGroup("").WithOutcome().MapGet("/filter", handler);
        app.MapGet("/adapter", () => adapt(handler()));
        await app.StartAsync();
        HttpClient client = app.GetTestClient();

        Assert.Equal(await Answer(client, "/adapter"), await Answer(client, "/filter"));
    }

    private static async Task<string> Answer(HttpClient client, string url)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        IEnumerable<string> headers = response.Content.Headers.Concat(response.Headers)
            .Where(h => h.Key is not "Date" and not "Server")
            .Select(h => $"{h.Key}: {string.Join(",", h.Value)}").Order();
        return $"{(int)response.StatusCode}\n{string.Join("\n", headers)}\n{await response.Content.ReadAsStringAsync()}";
    }
}
