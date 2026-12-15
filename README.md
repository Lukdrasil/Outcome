# Lukdrasil.Outcome

Return a value or an error. An endpoint can return the same result, and it becomes the HTTP response.

For .NET 11. The result types are C# unions and implement `IResult`, so there is nothing to register and nothing to convert.

```
dotnet add package Lukdrasil.Outcome
```

## Quick start

```csharp
public static class UserErrors
{
    public static readonly Error NotFound = Error.NotFound("USER.NOT_FOUND", "No such user.");
    public static Error EmailTaken(string email) => Error.Conflict("USER.EMAIL_TAKEN", $"{email} is already registered.");
}

public async Task<Result<User>> GetAsync(Guid id, CancellationToken ct) =>
    await db.Users.FindAsync([id], ct) is { } user ? user : UserErrors.NotFound;

// The endpoint is the service call.
app.MapGet("/users/{id}", (Guid id, UserService service, CancellationToken ct) => service.GetAsync(id, ct));
```

| The handler returns | Response |
| --- | --- |
| `Result<User>` with a value | 200 with the user |
| `Result` that succeeded | 204 |
| `Result<Created<User>>`, or any other `TypedResults` type | that response |
| an `Error` | problem details with the status of its type |
| `Error.Validation(...)` | the same, with `errors` per field |

The success response in OpenAPI follows from the return type. Announce the errors with `.ProducesError<NotFoundError>()`;
the status follows the error mapping.

MVC actions can return results as well.

## Types

- `Result`: success or `Error`
- `Result<T>`: value or `Error`
- `Result<T, TError>`: value or your own error type. `Result<Unit, TError>` has no value.

Values and errors convert implicitly.

A result is a struct and its default value is a failure, so a forgotten assignment never looks like a success.

## Reading a result

```csharp
if (result is Error error) return error;
Use(result.Value);

// the same in one step
if (!result.TryGetValue(out var user, out var error)) return error;

string text = result switch
{
    User user => user.Name,
    NotFoundError => "nobody",
    Error error => error.Description,
};
```

## Chaining

```csharp
public Task<Result> CancelAsync(int id) => FindAsync(id)
    .EnsureAsync(order => !order.IsShipped, OrderErrors.Shipped)
    .BindAsync(order => repository.DeleteAsync(order.Id));

// 201 with the address of the new order
app.MapPost("/orders", (PlaceOrder request, OrderService service) =>
    service.PlaceAsync(request).CreatedAtAsync(order => $"/orders/{order.Id}"));
```

| Step | What it does with a success |
| --- | --- |
| `Map` | changes the value |
| `Bind` | runs the next operation, which can fail |
| `Ensure` | fails when the value does not meet a condition |
| `CreatedAt` | answers 201 with the address |

`MapError` changes the error, and `Match` ends the chain. A step whose name ends with `Async` returns a task. It takes asynchronous work, or
continues a `Task<Result<T>>`, so one `await` covers the whole chain.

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

For a 5xx the client gets the code only. The description goes to the log, because it may name hosts, paths or tables.

Data for the client goes next to the code. Like the description, it stays out of a 5xx response:

```csharp
return Error.RateLimited("ORDER.QUOTA", "Too many pieces.").With("limit", 10);
```

Validation:

```csharp
return Error.Validation("email", "Not an e-mail address.");

// several results at once; field errors are merged
Result valid = Result.Combine(CheckName(name), CheckEmail(email));

// FluentValidation
return Error.Validation(outcome.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorMessage, e.ErrorCode)));
```

### Your own errors

Derive from the case the error belongs to. It gets the status of that case, and every `switch` already covers it.

```csharp
public sealed record QuotaExceeded(int Limit)
    : RateLimitError("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.");
```

## Changing how errors are answered

The same options work on three levels. The closest one wins: endpoint, then its groups, then the application, then the default.

```csharp
// the whole application
builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus<InvalidError>(422));

// a group, or a single endpoint
app.MapGroup("/orders").WithErrorMapping(o => o
    .CustomizeProblem<QuotaExceeded>((error, problem) => problem.Extensions["limit"] = error.Limit)
    .OnError<StockError>(error => TypedResults.Conflict(error.Product)));
```

| To | Use |
| --- | --- |
| answer an error with another status | `MapStatus<TError>` |
| add data to the problem, or change its status or title | `CustomizeProblem<TError>` |
| replace the whole response, or answer your own error type | `OnError<TError>`; return `null` to pass the error on |

On one level the most derived error type goes first, whatever the order of the calls. A status for a case also covers the errors derived
from it: `MapStatus<ConflictError>(400)` answers 400 to a `LockedError` too. `OnError` takes over the response completely, so the library does
not log those errors.

An endpoint that returns a custom error type without a handler fails when the routes are built, not on the first error.

[samples/Shop](https://github.com/Lukdrasil/Outcome/tree/main/samples/Shop) is a small application that uses all of this, including a
union as the error type.

## Good to know

- A handler that returns `IResult` can return a result as it is, and an error through `error.ToHttpResult()`.
- The package references the ASP.NET Core shared framework, as `Lukdrasil.Result` did. A container that runs your app needs the `aspnet`
  image, not `runtime`, and Blazor WebAssembly cannot use the package.
- A union as `TError` needs a cast: `return (StockError)new SoldOut(3);`. C# does not apply two conversions in a row.
- A result inside another object does not serialize to JSON; serialize the value or the error.

## Migrating from Lukdrasil.Error, Lukdrasil.Result and Lukdrasil.Validation

| Before | Now |
| --- | --- |
| `using Lukdrasil.Error; using Lukdrasil.Result;` | `using Lukdrasil.Outcome;` |
| `Result<T, Error>` | `Result<T>` (the long form still converts) |
| `Result<Error>`, `Result<VoidResult, Error>` | `Result` |
| `VoidResult` | `Unit` |
| `Result<T, Error>.Success(value, State.Created)` | `return value;`, and `TypedResults.Created(...)` in the endpoint |
| `Failure(error, State.NotFound)` | `Error.NotFound(code, description)` |
| `result.State == State.NotFound` | `result is NotFoundError` |
| `new ErrorBuilder().WithCode(c).WithDescription(d).Build()` | `Error.Failure(c, d)`, with `$"..."` for arguments |
| `new Error(c, ErrorSeverity.Warning, d)` | `Error.Invalid(c, d)`; for `Error` severity `Error.Failure(c, d)` |
| `new Error(code, error.Severity, text)` | `error with { Code = code, Description = text }` |
| `ValidationResult<T>`, `ExtendedError` | `Result<T>` with `Error.Validation(...)` |
| `result.ToHttpResult()` | `result` |
| `error.ToProblemDetails()` | `return error;`, or `error.ToHttpResult()` from a handler that returns `IResult` |

Beware of `Result<Error>`: it used to mean "no value". Now it would be a result whose *value* is an error, so replace it.

The status of an error now comes from its type. `ErrorSeverity.Warning` used to answer 400, which is `Error.Invalid` now.

[tools/migrate.py](https://github.com/Lukdrasil/Outcome/blob/main/tools/migrate.py) does the mechanical part of the table. What it leaves to you:

- A failure that carried `State.NotFound` or another state. The script lists them; build the error with the matching
  factory.
- `Result<T>?` is a `Nullable<T>` now, because results are structs. Read it through `.Value`, and write `(Result<T>?)null` in a conditional.
- The text of `Error.ToString()` changed (it starts with the type of the error and has no `Severity`). Look for it in stored audit records and log queries.
