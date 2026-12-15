# Lukdrasil.Results

Return a value or an error. An endpoint can return the same result, and it becomes the HTTP response.

For .NET 11. The result types are C# unions and implement `IResult`, so there is nothing to register and nothing to convert.

```
dotnet add package Lukdrasil.Results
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
| an `Error` | problem details with the status of its `Kind` |
| a `ValidationError` | the same, with `errors` per field |

The success response in OpenAPI follows from the return type. Announce the errors with `.ProducesErrors(ErrorKind.NotFound)`;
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
    ValidationError invalid => $"{invalid.Fields.Count} fields rejected",
    Error error => error.Description,
};
```

`Map`, `MapError`, `Bind` and `Match` exist too, with `MapAsync`, `MapErrorAsync` and `BindAsync` for tasks.

## Errors

| `ErrorKind` | Status | | `ErrorKind` | Status |
| --- | --- | --- | --- | --- |
| `Failure` (default) | 500 | | `Conflict` | 409 |
| `Invalid` | 400 | | `Unprocessable` | 422 |
| `Unauthorized` | 401 | | `TooManyRequests` | 429 |
| `Forbidden` | 403 | | `Upstream` | 502 |
| `NotFound` | 404 | | `Unavailable` | 503 |

For a 5xx the client gets the code only. The description goes to the log, because it may name hosts, paths or tables.

Validation:

```csharp
return Error.Validation("email", "Not an e-mail address.");

// several results at once; field errors are merged
Result valid = Result.Combine(CheckName(name), CheckEmail(email));

// FluentValidation
return Error.Validation(outcome.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorMessage, e.ErrorCode)));
```

## Changing how errors are answered

The same options work on three levels. The closest one wins: endpoint, then its groups, then the application, then the default.

```csharp
// the whole application
builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus(ErrorKind.Invalid, 422));

// a group, or a single endpoint
app.MapGroup("/orders").WithErrorMapping(o => o
    .CustomizeProblem<QuotaExceeded>((error, problem) => problem.Extensions["limit"] = error.Limit)
    .OnError<StockError>(error => TypedResults.Conflict(error.Product)));
```

| To | Use |
| --- | --- |
| answer a kind with another status | `MapStatus` |
| add data to the problem, or change its status or title | `CustomizeProblem<TError>` |
| replace the whole response, or answer your own error type | `OnError<TError>`; return `null` to pass the error on |

The most derived error type goes first, whatever the order of the calls. `OnError` takes over the response completely, so the library does
not log those errors.

An endpoint that returns a custom error type without a handler fails when the routes are built, not on the first error.

## Adding your own

```csharp
// an error with data
public sealed record QuotaExceeded(int Limit)
    : Error("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.", ErrorKind.TooManyRequests);

// a factory next to Error.NotFound
public static class AppErrors
{
    extension(Error)
    {
        public static Error Locked(string code, string description) => new LockedError(code, description);
    }
}
```

[samples/Shop](https://github.com/Lukdrasil/Results/tree/main/samples/Shop) is a small application that uses all of this: its own error category, errors
with data, a union as the error type and its own steps in a chain of results.

## Good to know

- A handler that returns `IResult` can return a result as it is, and an error through `error.ToHttpResult()`.
- The package references the ASP.NET Core shared framework, as `Lukdrasil.Result` did. A container that runs your app needs the `aspnet`
  image, not `runtime`, and Blazor WebAssembly cannot use the package.
- A result inside another object does not serialize to JSON; serialize the value or the error.

## Migrating from Lukdrasil.Error, Lukdrasil.Result and Lukdrasil.Validation

| Before | Now |
| --- | --- |
| `using Lukdrasil.Error; using Lukdrasil.Result;` | `using Lukdrasil.Results;` |
| `Result<T, Error>` | `Result<T>` (the long form still converts) |
| `Result<Error>`, `Result<VoidResult, Error>` | `Result` |
| `VoidResult` | `Unit` |
| `Result<T, Error>.Success(value, State.Created)` | `return value;`, and `TypedResults.Created(...)` in the endpoint |
| `Failure(error, State.NotFound)` | `Error.NotFound(code, description)` |
| `result.State == State.NotFound` | `result.Error.Kind == ErrorKind.NotFound` |
| `new ErrorBuilder().WithCode(c).WithDescription(d).Build()` | `Error.Failure(c, d)`, with `$"..."` for arguments |
| `ErrorSeverity` | `ErrorKind` |
| `ValidationResult<T>`, `ExtendedError` | `Result<T>` with `Error.Validation(...)` |
| `result.ToHttpResult()` | `result` |
| `error.ToProblemDetails()` | `return error;`, or `error.ToHttpResult()` from a handler that returns `IResult` |

Beware of `Result<Error>`: it used to mean "no value". Now it would be a result whose *value* is an error, so replace it.

The status of an error now comes from its kind. `ErrorSeverity.Warning` used to answer 400; give such errors `ErrorKind.Invalid`.

[tools/migrate.py](https://github.com/Lukdrasil/Results/blob/main/tools/migrate.py) does the mechanical part of the table. What it leaves to you:

- A failure that carried `State.NotFound` or another state. The script lists them; the error needs the matching `ErrorKind`.
- `Result<T>?` is a `Nullable<T>` now, because results are structs. Read it through `.Value`, and write `(Result<T>?)null` in a conditional.
- The text of `Error.ToString()` changed (`Kind` in place of `Severity`). Look for it in stored audit records and log queries.
