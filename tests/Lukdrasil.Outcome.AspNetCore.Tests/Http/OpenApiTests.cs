using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using static Lukdrasil.Outcome.AspNetCore.Tests.TestApp;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

public sealed class OpenApiTests
{
    [Fact]
    public async Task OpenApi_lists_the_announced_errors_with_the_mapped_status()
    {
        var answer = await Send(app => app.MapGroup("").WithErrorMapping(o => o.MapStatus<InvalidError>(422)).ProducesError<NotFoundError>()
            .MapGet("/x", Result () => Result.Success())
                .ProducesError<InvalidError>().ProducesError<UnprocessableError>().ProducesError<QuotaExceeded>().ProducesError<Discontinued>(), "/openapi/v1.json");

        JsonElement responses = Json(answer.Body).GetProperty("paths").GetProperty("/x").GetProperty("get").GetProperty("responses");
        Assert.Equal(["204", "404", "410", "422", "429", "default"], responses.EnumerateObject().Select(p => p.Name).Order());
        Assert.True(responses.GetProperty("422").GetProperty("content").TryGetProperty("application/problem+json", out _));
        Assert.Equal("#/components/schemas/HttpValidationProblemDetails", ProblemSchema(responses, "422"));
        Assert.Equal("#/components/schemas/ProblemDetails", ProblemSchema(responses, "404"));
    }

    private static string? ProblemSchema(JsonElement responses, string status) => responses.GetProperty(status).GetProperty("content")
        .GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString();

    [Fact]
    public async Task OpenApi_announces_a_built_in_sub_case_with_the_status_of_its_kind()
    {
        var answer = await Send(app => app.MapGroup("").WithErrorMapping(o => o.MapStatus<ConflictError>(400))
            .MapGet("/x", Result () => Result.Success()).ProducesError<LockedError>(), "/openapi/v1.json");

        JsonElement responses = Json(answer.Body).GetProperty("paths").GetProperty("/x").GetProperty("get").GetProperty("responses");
        Assert.Equal(["204", "400", "default"], responses.EnumerateObject().Select(p => p.Name).Order());
    }

    // The first error announced at a status decided its body, so the fields of a validation error went missing.
    [Fact]
    public async Task OpenApi_announces_the_fields_when_a_validation_error_shares_its_status()
    {
        var answer = await Send(app => app.MapGroup("").WithErrorMapping(o => o.MapStatus<ConflictError>(400))
            .MapGet("/x", Result () => Result.Success()).ProducesError<ConflictError>().ProducesError<InvalidError>().ProducesError<LockedError>(),
            "/openapi/v1.json");

        JsonElement responses = Json(answer.Body).GetProperty("paths").GetProperty("/x").GetProperty("get").GetProperty("responses");
        Assert.Equal(["204", "400", "default"], responses.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("#/components/schemas/HttpValidationProblemDetails", ProblemSchema(responses, "400"));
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
