# Lukdrasil.Outcome

Return a value or an error. An endpoint can return the same result, and it becomes the HTTP response.

For .NET 11. The result types are C# unions.

## Packages

| Package | Reference it from | Brings |
| --- | --- | --- |
| `Lukdrasil.Outcome` | every project that returns results: domain, contracts, application | `Result`, `Result<T>`, `Error`, `[ErrorStatus]` |
| `Lukdrasil.Outcome.AspNetCore` | projects that map endpoints, and the host | `WithOutcome`, `ToHttpResult`, `WithErrorMapping`, `ProducesError`, `CreatedAt` |

```
dotnet add package Lukdrasil.Outcome
dotnet add package Lukdrasil.Outcome.AspNetCore
```

The core references no ASP.NET Core, so a project that references only the core cannot name `HttpContext` or `ProblemDetails`. Both
packages use the namespace `Lukdrasil.Outcome` and share a version: the extension takes exactly its own version of the core.

Coding agents learn the library from the skill [lukdrasil-outcome](https://github.com/Lukdrasil/Outcome/tree/main/skills/lukdrasil-outcome). In Claude Code: `/plugin install lukdrasil-outcome --marketplace Lukdrasil/Outcome`.

## Quick start

```csharp
// The domain, with Lukdrasil.Outcome
public static class UserErrors
{
    public static readonly Error NotFound = Error.NotFound("USER.NOT_FOUND", "No such user.");
    public static Error EmailTaken(string email) => Error.Conflict("USER.EMAIL_TAKEN", $"{email} is already registered.");
}

public async Task<Result<User>> GetAsync(Guid id, CancellationToken ct) =>
    await db.Users.FindAsync([id], ct) is { } user ? user : UserErrors.NotFound;

// The host, with Lukdrasil.Outcome.AspNetCore: once, and every module maps into this group.
RouteGroupBuilder api = app.MapGroup("").WithOutcome();

// The endpoint is the service call.
api.MapGet("/users/{id}", (Guid id, UserService service, CancellationToken ct) => service.GetAsync(id, ct));
```

`WithOutcome()` makes each endpoint of the group that returns a result or an error answer with it. Other endpoints stay as they are. Only the
host calls it. A module's endpoint project references the extension for `ProducesError`, `WithErrorMapping` and `CreatedAt`, and maps into
the group the host gives it. An endpoint outside such a group cannot write a result: the request fails with an exception that names `WithOutcome()`.

| The handler returns | Response |
| --- | --- |
| `Result<User>` with a value | 200 with the user |
| `Result` that succeeded | 204 |
| `Result<Created<User>>`, or any other `TypedResults` type | that response |
| a success whose value is `null` | 204 |
| an `Error` | problem details with the status of its type |
| `Error.Validation(...)` | the same, with `errors` per field |

OpenAPI needs no call either: the success response follows from the return type, and every endpoint of the group that returns a result or an
error documents a problem as its `default` response. Where a client needs the exact status, add `.ProducesError<NotFoundError>()`.

### Where an `IResult` is needed

`ToHttpResult()` turns a `Result<T>` into a `ResultHttpResult<T>`, a `Result` into a `ResultHttpResult<Unit>` and an `Error` into an
`ErrorHttpResult`. Each is an `IResult` that answers as in the table, so it works without `WithOutcome()`. Declared as the return type, it
describes itself to OpenAPI as a result does. Use it in a handler declared to return `IResult`, in `OnError` (see below), and in MVC:

```csharp
api.MapGet("/users/{id}", async Task<IResult> (Guid id, UserService service, CancellationToken ct) =>
    (await service.GetAsync(id, ct)).ToHttpResult());

public sealed class UsersController(UserService service) : ControllerBase
{
    [HttpGet("/users/{id}")]
    public async Task<ResultHttpResult<User>> Get(Guid id, CancellationToken ct) => (await service.GetAsync(id, ct)).ToHttpResult();
}
```

MVC has no filter for results: an action returns `ToHttpResult()`. There OpenAPI does not read the `default` response from a return type,
so add it once for all actions:

```csharp
builder.Services.AddControllers(o => o.Filters.Add(new ProducesDefaultResponseTypeAttribute(typeof(ProblemDetails))));
```

## Types

- `Result`: success or `Error`
- `Result<T>`: value or `Error`

Values and errors convert implicitly.

A result is a struct and its default value is a failure, so a forgotten assignment never looks like a success.

Two results are equal when both succeed with equal values or fail with equal errors. `result == error` asks whether the result failed with
that error. A result is never null, so `result == null` is false, and so is `result == default`: write `default(Result<User>)`.

## Reading a result

```csharp
if (!result.TryGetValue(out var user, out var error)) return error;
Use(user);

string text = result switch
{
    User found => found.Name,
    NotFoundError => "nobody",
    Error other => other.Description,
};
```

A success with a null value, as in a `Result<string?>`, matches no type pattern. Give it a `null =>` arm.

`if (result.IsFailure(out var error)) return error;` reads a `Result` without a value, or a `Result<T>` when only the error matters.
`if (result is Error error) return error;` works too, but the name `error` then belongs to the whole method, so a second check needs another
name. With `out` you reuse it: `out error`.

A value that may be missing becomes a result with `ToResult`: `users.Find(id).ToResult(UserErrors.NotFound)`. `ToResultAsync` does the same
for a task. `ToResult` on a task does not compile, because the task would become the value.

## Several steps

The first failure ends the query. A step can be synchronous or a task, with a value or without:

```csharp
public Task<Result<Order>> PlaceAsync(PlaceOrder request) =>
    from customer in FindCustomerAsync(request.CustomerId)   // Task<Result<Customer>>
    from _ in CheckQuota(customer, request.Quantity)         // Result
    from order in SaveAsync(customer, request)               // Task<Result<Order>>
    select order;
```

A query with a task in it is a task. The first `from` may be synchronous as well.

The same with methods, which is shorter when each step needs only the previous one:

```csharp
public Task<Result> CancelAsync(int id) => FindAsync(id)
    .EnsureAsync(order => !order.IsShipped, OrderErrors.Shipped)
    .BindAsync(order => repository.DeleteAsync(order.Id));

// 201 with the address of the new order
api.MapPost("/orders", (PlaceOrder request, OrderService service) =>
    service.PlaceAsync(request).CreatedAtAsync(order => $"/orders/{order.Id}"));
```

| Step | What it does with a success |
| --- | --- |
| `Map` | changes the value |
| `Bind` | runs the next operation, which can fail |
| `Ensure` | fails when the value does not meet a condition, or with the error of a check that returns a `Result`; the value stays |
| `Tap` | runs an action with the value, for logging and the like. `TapAsync` awaits an asynchronous one: `Tap(async ...)` does not compile, because nothing would await it |
| `WithoutValue` | drops the value |
| `CreatedAt` | answers 201 with the address |

`MapError` changes the error, `TapError` sees it, and `Match` ends the chain. A step whose name ends with `Async` returns a task. It takes
asynchronous work, or continues a `Task<Result<T>>`, so one `await` covers the whole chain, `MatchAsync` included. For a `ValueTask<Result<T>>`
call `.AsTask()` first. Every step exists for `Result<T>`, `Result` and a task of either; `Result` has no `WithoutValue`.

## Errors

`Error` is a union too: a closed set of eight cases. A `switch` over them needs no default branch.

| Case | Status | Factory | More specific |
| --- | --- | --- | --- |
| `InvalidError` | 400 | `Error.Invalid`, `Error.Validation` | `UnprocessableError` 422, `Error.Unprocessable` |
| `UnauthorizedError` | 401 | `Error.Unauthorized` | |
| `ForbiddenError` | 403 | `Error.Forbidden` | |
| `NotFoundError` | 404 | `Error.NotFound` | |
| `ConflictError` | 409 | `Error.Conflict` | `LockedError` 423, `Error.Locked` |
| `RateLimitError` | 429 | `Error.RateLimited` | |
| `UnavailableError` | 503 | `Error.Unavailable` | `UpstreamError` 502, `Error.Upstream` |
| `FailureError` | 500 | `Error.Failure` | |

The client gets a problem details body with the code as its `title`:

```json
{ "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5", "title": "ORDER.NOT_FOUND", "status": 404, "detail": "No such order." }
```

`builder.Services.AddProblemDetails()` adds the `traceId`, and its customizations apply to these responses too.

For a 5xx the client gets the code only. The description goes to the log, because it may name hosts, paths or tables. The log category is
`Lukdrasil.Outcome`: a 4xx is logged at `Debug`, a 5xx at `Error`, and an error hidden behind a `PublicError` at `Information`. An error
whose own status is a 5xx is logged at `Error` also when it is hidden or an `OnError` handler answered it.

Data for the client goes next to the code. Like the description, it stays out of a 5xx response:

```csharp
return Error.RateLimited("ORDER.QUOTA", "Too many pieces.").With("limit", 10);
```

The names of problem details members (`type`, `title`, `status`, `detail`, `instance`, `errors`, `errorCodes`) are taken in any case, so `Status` is too; `With` throws for them, and so does the response when `WriteDetails` or `CustomizeProblem` adds data under one of them.

Validation:

```csharp
return Error.Validation("email", "Not an e-mail address.");

// Makes one value from 2 to 4 results. The client gets the field errors of all of them at once.
Result<User> user = Result.Combine(Name.Create(name), Email.Create(email), (name, email) => new User(name, email));

// The same for results without a value, and for a collection.
Result valid = Result.Combine(CheckName(name), CheckEmail(email));
Result<IReadOnlyList<Line>> lines = Result.Combine(request.Lines.Select(Line.Create));

// A result without a value among results with one: WithoutValue() on the others, or a Result<Unit>.
Result<Customer> customer = Result.Combine(Name.Create(name), (Result<Unit>)CheckAge(age), (name, _) => new Customer(name));

// FluentValidation
if (!outcome.IsValid)
{
    return Error.Validation(outcome.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorMessage, e.ErrorCode)));
}
```

A single error comes out of `Combine` as it went in. Among several, any other error goes before field errors, because then the fields do not
matter. An error type of your own is never merged with others, not even one derived from `InvalidError`.

A field error with a code adds `errorCodes` to the response. It has one code per message of a field, in the same order, and `null` for a
message without one. A field whose messages have no code is left out:

```json
{ "errors": { "name": ["Required.", "Too short."], "age": ["Must be positive."] }, "errorCodes": { "name": ["NAME.REQUIRED", null] } }
```

Attributes on a request type, checked by the `AddValidation()` of ASP.NET Core, answer before your handler runs. The error mapping below does
not apply to that response.

### Your own errors

Derive from the case the error belongs to. It gets the status of that case, and every `switch` already covers it.

```csharp
public sealed record QuotaExceeded(int Limit)
    : RateLimitError("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.");
```

The error can also say what the client gets. All three are optional, and all three work in a project that references only the core:

```csharp
// another status
[ErrorStatus(410)]
public sealed record Discontinued(string Replacement) : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.")
{
    // more data: after that of With, and not for a 5xx
    protected override void WriteDetails(IDictionary<string, object?> details) => details["replacement"] = Replacement;
}

public sealed record OtherCustomersOrder(int Id) : ForbiddenError("ORDER.OTHER_CUSTOMER", $"Order {Id} belongs to somebody else.")
{
    // another error; this one stays in the log
    protected override Error PublicError => OrderErrors.NotFound;
}
```

A property of your error never reaches the client by itself. `WriteDetails` adds data only. To change the `title` or `type` of the problem, use
`CustomizeProblem` (below).

## Changing how errors are answered

For rules that concern more than one error, or an error of somebody else. The same options work for an endpoint, a group and the application:

```csharp
// the whole application
builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus<InvalidError>(422));

// a group, or a single endpoint
api.MapGroup("/orders").WithErrorMapping(o => o
    .CustomizeProblem<ConflictError>((error, problem) => problem.Extensions["help"] = "https://example.com/conflicts")
    .OnError<QuotaExceeded>(error => TypedResults.Text($"At most {error.Limit} pieces.", statusCode: 429)));
```

The rules of an endpoint are read at its first error and kept, so set them before the application starts. An error answered outside an
endpoint, for example by a middleware with `error.ToHttpResult().ExecuteAsync(context)`, follows the rules of the application.

| To | Use |
| --- | --- |
| answer an error with another status | `MapStatus<TError>` |
| add data to the problem, or change its title | `CustomizeProblem<TError>` |
| answer with another error | `OnError<TError>` that returns `error.ToHttpResult()` |
| replace the whole response | `OnError<TError>`; return `null` to pass the error on |

The status comes from the first of these that has one:

1. `MapStatus` for this very error type, or for the type it inherits `[ErrorStatus]` from
2. `[ErrorStatus]` on the error
3. `MapStatus` for its kind: `MapStatus<ConflictError>(400)` answers 400 to a `LockedError` too
4. the table above

Nothing else changes it, so OpenAPI and the response agree as long as `ProducesError` names the right type (see below). `CustomizeProblem` throws when it sets `problem.Status`, and `WriteDetails` when it adds `status`. Where the
status depends on the data, answer with another error:

```csharp
.OnError<QuotaExceeded>(error => error.Limit == 0 ? Error.Forbidden("ORDER.CLOSED", "No orders today.").ToHttpResult() : null)
```

That error gets its problem response, and no handler is asked about it.

Of several of your rules, one for the very type of the error wins on any level. Among the others, the endpoint goes before its groups and the groups
before the application. On one level the most derived type goes first, and of two calls for one type the last. `CustomizeProblem` applies all
of them, the strongest one last, and after `WriteDetails`.

An `OnError` for a kind also answers the errors that define their own output. An error with a `PublicError` is hidden from rules for its kind;
only one for its very type applies. A public error may have a `PublicError` of its own; a chain of more than 16 throws. `ProducesError` does
not know the public error, so announce that one, or the original when it has a `MapStatus` of its own.

The library logs an error that an `OnError` handler answered only when the response hides something: one with a `PublicError` at
`Information`, one whose own status is a 5xx at `Error`.

[samples/Shop.Domain](https://github.com/Lukdrasil/Outcome/tree/main/samples/Shop.Domain) and [samples/Shop](https://github.com/Lukdrasil/Outcome/tree/main/samples/Shop)
are a small application with most of this. The domain references only the core, the host the extension.

## Good to know

- `Result`, `Result<T>` and `Error` are not `IResult`. A handler declared to return `IResult` returns `ToHttpResult()`.
- `Lukdrasil.Outcome.AspNetCore` references the ASP.NET Core shared framework, as `Lukdrasil.Result` did. A container that runs your host
  needs the `aspnet` image, not `runtime`. The core references no framework beyond .NET.
- The `default` response in OpenAPI is listed as `application/json`. The real one is `application/problem+json`, as ASP.NET Core does not let a
  library set it for that response only.
- A failure that is not an error, such as a list of refused rows, does not fit a result. Use a union of your own: `union Import(Report, Refusals);`.
- A handler lambda that returns an error on one path and a value on another needs its return type:
  `async Task<Result<User>> (int id) => ...`. Without it C# reports CS1678, that the parameter should be an `HttpContext`.
- A result inside another object does not serialize to JSON; serialize the value or the error. The JSON of an error is for messages and
  records of your own: it holds everything, also what a response leaves out. Read back into its derived type, an error gets its properties but not the data of
`With`.

## Native AOT

Both packages are trimming and AOT compatible. In a `PublishAot` application:

- let the JSON options write problem details in one of two ways. Without either the first request fails and says so.
  - call `builder.Services.AddProblemDetails()`. It adds the `traceId` and runs `CustomizeProblemDetails`, and ASP.NET writes the problem.
  - put `ProblemDetails` and `HttpValidationProblemDetails` in your `JsonSerializerContext` and leave out `AddProblemDetails()`. The
    library then writes the problem itself, in about half the time and memory. [ADR 0001](https://github.com/Lukdrasil/Outcome/blob/main/docs/adr/0001-the-library-writes-the-problem-json.md)
    lists the JSON settings that still leave it to ASP.NET.
- put each result type that an endpoint of a `WithOutcome()` group declares in your `JsonSerializerContext`:
  `[JsonSerializable(typeof(Result<User>))]`, `[JsonSerializable(typeof(Result))]`, `[JsonSerializable(typeof(Result<Created<User>>))]`, and
  the error type of an endpoint declared to return an error. The generated endpoint code asks for these when it builds the endpoint, although
  the library writes the answer. Without the line the application starts, but the first request fails with a message that names the line
  to add, and every request after it answers 500, as the endpoints are built at the first request. Each run names one missing line. An
  endpoint that returns `ToHttpResult()` needs no line.
- put the values your endpoints return, and the types of the data you add to problems with `With`, `WriteDetails` or `CustomizeProblem`, in
  your `JsonSerializerContext`. `string` and `int` need nothing, other types such as `double` or `DateTimeOffset` do.
- serializing an error to JSON needs `Error`, its derived type, for example `NotFoundError`, and the types of its data in your context.

[samples/Aot](https://github.com/Lukdrasil/Outcome/tree/main/samples/Aot) is published with Native AOT. CI publishes it and checks its answers.

## Migrating from Lukdrasil.Error, Lukdrasil.Result and Lukdrasil.Validation

See [MIGRATION.md](https://github.com/Lukdrasil/Outcome/blob/main/MIGRATION.md). A script does the mechanical part.

Coming from 0.0.1, see [From 0.0.1 to 0.1.0](https://github.com/Lukdrasil/Outcome/blob/main/MIGRATION.md#from-001-to-010).
