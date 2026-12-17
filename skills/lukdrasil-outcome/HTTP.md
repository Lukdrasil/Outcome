# HTTP

Everything here needs `Lukdrasil.Outcome.AspNetCore`.

## The host

The host maps every endpoint into one group with `WithOutcome()`, once:

```csharp
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<UserService>();

WebApplication app = builder.Build();
RouteGroupBuilder api = app.MapGroup("").WithOutcome();
api.MapUsers();
app.Run();
```

`AddProblemDetails()` adds the `traceId` to problems and runs its customizations on them. A container that runs the host needs the `aspnet`
image.

## Endpoints

A module maps into the group the host hands it. The endpoint is the service call and returns its result as it is:

```csharp
public static class UserEndpoints
{
    // api is the group of the host, so every endpoint here answers with its result.
    public static void MapUsers(this IEndpointRouteBuilder api)
    {
        RouteGroupBuilder users = api.MapGroup("/users");

        users.MapGet("/{id:guid}", (Guid id, UserService service, CancellationToken ct) => service.GetAsync(id, ct));

        users.MapPost("/", (RegisterUser request, UserService service, CancellationToken ct) =>
            service.RegisterAsync(request, ct).CreatedAtAsync(user => $"/users/{user.Id}"));

        // The default problem response is documented anyway; announce an error where a client needs its exact status.
        users.MapDelete("/{id:guid}", (Guid id, UserService service, CancellationToken ct) => service.DeleteAsync(id, ct))
            .ProducesError<UserIsAdmin>();
    }
}
```

| The handler returns | Response |
| --- | --- |
| `Result<User>` with a value | 200 with the user |
| `Result` that succeeded | 204 |
| a success whose value is `null` | 204 |
| `Result<Created<User>>` from `CreatedAt`, or any other `TypedResults` type as the value | that response |
| an `Error` | problem details with the status of its kind |
| `Error.Validation(...)` | the same, with `errors` per field |

- An endpoint outside a `WithOutcome()` group that returns a result fails at the request, with an exception that names `WithOutcome()`.
- A handler lambda that returns an error on one path and a value on another needs its return type, `async Task<Result<User>> (Guid id) => ...`.
  Without it C# reports CS1678, that the parameter should be an `HttpContext`.

## Where an `IResult` is needed

`ToHttpResult()` turns a result or an error into an `IResult` that answers as in the table, also outside a `WithOutcome()` group:

```csharp
api.MapGet("/users/{id:guid}/card", async Task<IResult> (Guid id, UserService service, CancellationToken ct) =>
    (await service.GetAsync(id, ct)).ToHttpResult());
```

Use it in a handler declared to return `IResult`, in `OnError` to answer with another error, in a middleware
(`error.ToHttpResult().ExecuteAsync(context)`), and in an MVC action, which returns `ResultHttpResult<User>`. `Result`, `Result<T>` and
`Error` are no `IResult` themselves.

## Changing how errors are answered

A rule that belongs to one error type goes on the type (ERRORS.md). The error mapping is for rules that span several errors, or for errors
of somebody else, on the application, a group or an endpoint:

```csharp
// the whole application
builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus<InvalidError>(422));

// a group, or a single endpoint
api.MapGroup("/orders").WithErrorMapping(o => o
    .CustomizeProblem<ConflictError>((error, problem) => problem.Extensions["help"] = "https://example.com/conflicts")
    .OnError<QuotaExceeded>(error => error.Limit == 0 ? Error.Forbidden("ORDER.CLOSED", "No orders today.").ToHttpResult() : null));
```

| To | Use |
| --- | --- |
| answer an error with another status | `MapStatus<TError>` |
| add data to the problem, or change its `title` or `type` | `CustomizeProblem<TError>` |
| answer with another error, for example when the status depends on the data | `OnError<TError>` returning `otherError.ToHttpResult()` |
| replace the whole response | `OnError<TError>` returning any `IResult`; `null` passes the error on |

- The status comes from the first that has one: `MapStatus` for the very type, `[ErrorStatus]` on the error, `MapStatus` for its kind, the
  kind's own status. `CustomizeProblem` that sets `problem.Status` throws.
- A rule for the very type of the error wins on any level. Among the others, the endpoint goes before its groups and the groups before the
  application; on one level the most derived type goes first.
- An endpoint reads its rules at its first error and keeps them, so configure them before the application starts.

## OpenAPI

Every endpoint of a `WithOutcome()` group that returns a result documents a problem as its `default` response, and its success response
follows from the return type. `.ProducesError<TError>()` on an endpoint or a group adds the exact status of an error. For an error with a
`PublicError`, announce the public one.

## Native AOT

In a `PublishAot` application, the `JsonSerializerContext` lists each result type an endpoint of a `WithOutcome()` group declares, the
values, and `ProblemDetails` with `HttpValidationProblemDetails` unless the host calls `AddProblemDetails()`:

```csharp
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Result<User>))]
[JsonSerializable(typeof(Result<Created<User>>))]
[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(RegisterUser))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal sealed partial class AppJson : JsonSerializerContext;
```

```csharp
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJson.Default));
```

- An endpoint declared to return an error type needs that type in the context. An endpoint that returns `ToHttpResult()` needs no line for
  its result.
- The types of data added with `With`, `WriteDetails` or `CustomizeProblem` go in the context too; `string` and `int` need nothing.
- Without a result line, the application starts, but the first request fails with a message that names the line to add, and every
  request after it answers 500: the endpoints are built at the first request. The message names one missing line. Add it, run again, and
  repeat until requests succeed.
