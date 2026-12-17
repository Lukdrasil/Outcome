using System.Text.Json.Serialization;

using Lukdrasil.Outcome;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

// A small application published with Native AOT. PublishAot turns on the Request Delegate Generator, so this project also checks that the generated
// endpoint code compiles against results.
WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJson.Default));
if (builder.Configuration["ProblemDetailsService"] != "off")
{
    builder.Services.AddProblemDetails();
}

builder.Services.AddOpenApi();
builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus<InvalidError>(StatusCodes.Status422UnprocessableEntity));

WebApplication app = builder.Build();
app.MapOpenApi();
RouteGroupBuilder api = app.MapGroup("").WithOutcome();

Dictionary<int, User> users = new() { [1] = new User(1, "Ada") };

api.MapGet("/users/{id:int}", (int id) => users.GetValueOrDefault(id).ToResult(Error.NotFound("USER.NOT_FOUND", "No such user.")));

api.MapGet("/users/{id:int}/name", async Task<Result<string>> (int id) =>
{
    await Task.Yield();
    return users.TryGetValue(id, out User? user) ? user.Name : Error.NotFound("USER.NOT_FOUND", "No such user.");
});

api.MapPost("/users", (NewUser request) => NameOf(request)
    .Map(name => users[users.Count + 1] = new User(users.Count + 1, name))
    .CreatedAt(user => $"/users/{user.Id}"))
    .ProducesError<InvalidError>();

api.MapDelete("/users/{id:int}", (int id) => users.Remove(id) ? Result.Success() : Error.Conflict("USER.IN_USE", "The user has orders."));

api.MapGet("/limit", () => Result.Failure(Error.RateLimited("LIMIT", "Too many requests.").With("limit", 5)));

app.MapGet("/answers/{id:int}", IResult (int id) => users.GetValueOrDefault(id).ToResult(Error.NotFound("USER.NOT_FOUND", "No such user.")).ToHttpResult());

app.Run();

static Result<string> NameOf(NewUser request) =>
    string.IsNullOrWhiteSpace(request.Name) ? Error.Validation("name", "A name is required.", "NAME.EMPTY") : request.Name;

internal sealed record User(int Id, string Name);

internal sealed record NewUser(string? Name);

[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(NewUser))]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Result<User>))]
[JsonSerializable(typeof(Result<string>))]
[JsonSerializable(typeof(Result<Created<User>>))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal sealed partial class AppJson : JsonSerializerContext;
