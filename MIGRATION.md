# Migrating to Lukdrasil.Outcome

From `Lukdrasil.Error`, `Lukdrasil.Result` and `Lukdrasil.Validation`. The three packages become `Lukdrasil.Outcome`, for .NET 11 only, and
`Lukdrasil.Outcome.AspNetCore` for the projects that map endpoints. Already on Lukdrasil.Outcome 0.0.1? See
[From 0.0.1 to 0.1.0](#from-001-to-010).

The guide was checked on two real applications with 12 000 and 7 600 tests. The script did most of the edits; the compiler found nearly all
of the rest. Neither application used `Lukdrasil.Validation`, so that part was checked on small examples only.

- [Order of work](#order-of-work)
- [What replaces what](#what-replaces-what)
- [Your own error types](#your-own-error-types)
- [What the script leaves to you](#what-the-script-leaves-to-you)
- [Tests](#tests)
- [What changes for clients and logs](#what-changes-for-clients-and-logs)
- [From 0.0.1 to 0.1.0](#from-001-to-010)

## Order of work

1. Move the application to .NET 11. Start from a clean checkout, so that you can throw the result away and run the script again.
2. In `Directory.Packages.props` replace the old packages (with `Lukdrasil.Validation.Fluent` there are four) with `Lukdrasil.Outcome`. Without that file, correct the
   version in each project after the script has run. Then add `Lukdrasil.Outcome.AspNetCore` to the projects that map endpoints and to the
   host, and in the host map them into one group: `RouteGroupBuilder api = app.MapGroup("").WithOutcome();`.
3. List the types you use as the second argument of `Result<T, TError>`:

   ```
   grep -rhoE "Result<.+, *[A-Za-z.]+>" --include=*.cs . | grep -oE "[A-Za-z.]+>$" | sort | uniq -c
   ```

   `Error` needs nothing. Change each of the others by [Your own error types](#your-own-error-types) first.
4. Run [tools/migrate.py](tools/migrate.py) in the root, with the names of those types that now derive from `Error`:

   ```
   python3 migrate.py OrderError
   ```

   It prints every failure whose `State` decided the HTTP status. Keep the list.
5. Go through the list and build each error with the matching factory, for example `Error.NotFound`.
6. Build, and fix what the compiler reports. A few wrong lines can produce many messages, so build again after each round.
7. Run the tests and read [Tests](#tests).

## What replaces what

| Before | Now |
| --- | --- |
| `using Lukdrasil.Error; using Lukdrasil.Result;` | `using Lukdrasil.Outcome;` |
| `Result<T, Error>` | `Result<T>` |
| `Result<Error>`, `Result<VoidResult, Error>` | `Result` |
| `Result<T, YourError>` | `Result<T>`, see [Your own error types](#your-own-error-types) |
| `VoidResult` | `Unit` |
| `Result<T, Error>.Success(value)` | `return value;` |
| `Result<T, Error>.Success(value, State.Created)` | `return value;`, and `.CreatedAtAsync(...)` or `TypedResults.Created(...)` in the endpoint |
| `Result<T, Error>.Failure(error)` | `return error;` |
| `Failure(error, State.NotFound)` | `return Error.NotFound(code, description);` |
| `result.State == State.NotFound` | `result is NotFoundError` |
| `new ErrorBuilder().WithCode(c).WithDescription(d).Build()` | `Error.Failure(c, d)`, with `$"..."` for arguments |
| `new Error(c, ErrorSeverity.Warning, d)` | `Error.Invalid(c, d)` |
| `new Error(c, ErrorSeverity.Error, d)` | `Error.Failure(c, d)` |
| `new Error(code, error.Severity, text)` | `error with { Code = code, Description = text }` |
| `ValidationResult<T>`, `ExtendedError` | `Result<T>` with `Error.Validation(...)` |
| `result.ToHttpResult()` | `result`, from an endpoint of a group with `WithOutcome()`. Where the handler returns `IResult`, `result.ToHttpResult()` |
| `error.ToProblemDetails()` | `return error;`, from an endpoint of a group with `WithOutcome()`. Where the handler returns `IResult`, `error.ToHttpResult()` |

The status comes from the type of the error now, not from a `State` next to it.

**Beware of `Result<Error>`.** It used to mean "no value". Now it would be a result whose *value* is an error. The script replaces it.

## Your own error types

The error of a result is always an `Error`. Which of the four cases is yours?

### An error with an enum code

Derive from the library error it is closest to. Give the enum another name than `Code`, which is a string in `Error`.

```csharp
// before
public sealed record OrderError(OrderErrorCode Code, string Message);

// now
public sealed record OrderError(OrderErrorCode Reason, string Description) : InvalidError(Reason.ToString(), Description)
{
    // One reason needs another status than the 400 of InvalidError.
    protected override Error PublicError => Reason == OrderErrorCode.NotFound ? NotFound(Code, Description) : this;
}
```

The code that translated `OrderError` to a status in the endpoint can go.

Where the code or a test reads the reason from a result, `result.Error` is an `Error`. One extension keeps those places short:

```csharp
public static class OrderErrorReason
{
    extension(Error error)
    {
        public OrderErrorCode? Reason => (error as OrderError)?.Reason;
    }
}

if (result.Error.Reason == OrderErrorCode.Overlap) …
```

Helpers that take or return your type now often need `Error`: a method that returns `Task<OrderError?>`, or one that gets `result.Error` as
an argument.

Do two layers have a type of the same name? Then `(OrderError)result.Error` compiles with the wrong one and fails at run time. Where you
only need the code, compare strings: `nameof(OrderErrorCode.NotFound) == result.Error.Code`. To pass an error from one layer to another, use
`MapError`:

```csharp
return result.MapError(error => error is Domain.OrderError refusal ? ToContract(refusal) : error);
```

### An error with its own data

Keep the data as properties, and say what the client may see:

```csharp
public sealed record StepFailed(Step Step, Error Cause) : FailureError(Cause.Code, Cause.Description)
{
    protected override Error PublicError => Cause;   // the client gets the cause, the log gets all of it
}

if (result is StepFailed { Step: Step.Discovery } failed) …
```

### A failure that is not an error

`Result<Binding, IReadOnlyList<DayResult>>` carries data on both sides. Use a union of your own:

```csharp
internal union BoundDays(Binding, IReadOnlyList<DayResult>);

if (bound is IReadOnlyList<DayResult> refused) return refused;
```

The same fits a body that a standard prescribes, such as an OAuth error. The type stays as it is, only the result around it goes:

```csharp
internal union ParsedTokenRequest(ClientCredentialsRequest, OAuthTokenError);
```

If such a union is generic, add `where T : notnull`. Without it the compiler wants every `switch` to handle `null`.

### A plain string

`Result<T, string>` becomes `Result<T>` with a code of its own: `return Error.Invalid("STATE.REJECTED", text);`.

## What the script leaves to you

| Compiler or symptom | What to do |
| --- | --- |
| `Nullable<Result<T>>`: results are structs, so `Result<T>?` changed its meaning | Read it through `.Value`; write `(Result<T>?)null` in a conditional |
| CS0411: `Helper<T>(Result<T>)` called with a `Result` | Add an overload for `Result`. The conversion to `Result<Unit>` does not help the compiler find `T` |
| `result.Map(_ => TypedResults.Ok())` on a `Result` | `result.Bind(() => Result.Success(TypedResults.Ok()))`. Or return the result itself and answer 204 |
| CS0246 in a file that used `var` only | Add `using Lukdrasil.Outcome;` |
| `'Unit' does not contain …` in a lambda | The lambda has another mistake. Fix that one first |
| `default(Result<T>)` | It is a failure now. Give it a value |

### Validation

The script changes the packages, the `using`s and `ValidationResult<T>`. These need your hand:

| Before | Now |
| --- | --- |
| `ExtendedError(code, text, field)` | `new FieldError(field, text, code)`, inside `Error.Validation(...)` |
| `new ValidationError(errors)`, `.Add(error)` | `Error.Validation(fields)` with all the fields |
| `first.And(second)` | `Result.Combine(first, second, (a, b) => …)` |
| `result.Validate<T, TValidator>()`, `failures.ToValidationError()` | run the validator, then `Error.Validation(outcome.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorMessage, e.ErrorCode)))` |

## Tests

- **Exact types.** `Assert.IsType<InvalidError>(result.Error)` fails for an error derived from it. Use `IsAssignableFrom`, or check the status
  of the response.
- **Wrong cast.** See the two layers with one name above. The compiler does not find these.
- **Architecture rules.** Lists of allowed packages need the new name. A rule such as "a public type must be used by another module" can
  report your error type: other modules now see `Error` only, so the type can become internal.
- **Text of errors.** See below.

## What changes for clients and logs

The compiler reports none of this. Compare the responses of a few endpoints before and after.

If the application answered through `result.ToHttpResult()`:

| Before | Now |
| --- | --- |
| `Success(value)` without a state: 200 **without a body** | 200 with the value. Return `Result` where the client should not get it |
| `State.Created`: 201 without a body | 201 with the value, through `.CreatedAtAsync(...)` |
| `Failure(error)` without a state: **400**, whatever the error | the status of the error, so 500 for `Error.Failure` |
| `State.NotFound`: 404 without a body; the other problems had a general text | problem details with the code and the description of the error |
| `State.Unauthorized`, `State.Forbidden`: the sign-in scheme decided, for example by a redirect | 401 and 403 with problem details |

If it answered through `error.ToProblemDetails()`:

| Before | Now |
| --- | --- |
| `ErrorSeverity.Warning` and `Info`: 400 | the same with `Error.Invalid` |
| `ErrorSeverity.Error`: 500 **with the description** | 500 with the code only; the description goes to the log |

And always:

- A success with `null` answers 204.
- `Error.ToString()` starts with the type and has no severity: `FailureError { Code = …, Description = … }`. Look for it in stored audit
  records, alerts and log queries.
- OpenAPI has a `default` problem response on every endpoint of a `WithOutcome()` group that returns a result. Generated clients may change.

## From 0.0.1 to 0.1.0

The package is split in two. `Lukdrasil.Outcome` no longer references ASP.NET Core, so `Result`, `Result<T>` and `Error` are no longer
`IResult`. `Lukdrasil.Outcome.AspNetCore` turns them into responses. What a client gets does not change. [ADR 0003](docs/adr/0003-aspnetcore-in-a-package-of-its-own.md)
says why.

1. Keep `Lukdrasil.Outcome` in the projects that only return results. Give the projects that map endpoints, and the host,
   `Lukdrasil.Outcome.AspNetCore` 0.1.0. It brings the core.
2. In the host, map every endpoint into one group: `RouteGroupBuilder api = app.MapGroup("").WithOutcome();`, and hand `api` to the modules.
3. Build, and fix what the compiler reports with the table below.
4. With Native AOT, start the application and send it a request. A missing line of the `JsonSerializerContext` fails the first request
   with a message that names it, and every request after it answers 500. The message names one line: add it, publish again, and repeat
   until requests succeed.

| 0.0.1 | 0.1.0 |
| --- | --- |
| `Lukdrasil.Outcome` in a project that maps endpoints, or in the host | `Lukdrasil.Outcome.AspNetCore` |
| an endpoint that returns a result or an error answers with it and describes it to OpenAPI, wherever it is mapped | the same in a group with `WithOutcome()`. Outside one, the request fails with an exception that names `WithOutcome()` |
| `Result`, `Result<T>` and `Error` implement `IResult` and `IEndpointMetadataProvider` | they do not. `ToHttpResult()` returns a `ResultHttpResult<T>`, a `ResultHttpResult<Unit>` or an `ErrorHttpResult`, which do |
| `IResult () => result`, `IResult () => error` | `IResult () => result.ToHttpResult()`, `IResult () => error.ToHttpResult()` |
| an MVC action that returns `Result<User>` | one that returns `ResultHttpResult<User>`: `result.ToHttpResult()` |
| `OnError<QuotaExceeded>(e => Error.Forbidden(...))` | `OnError<QuotaExceeded>(e => Error.Forbidden(...).ToHttpResult())` |
| `((IResult)error).ExecuteAsync(context)`, in a middleware | `error.ToHttpResult().ExecuteAsync(context)` |
| `protected override void WriteTo(ProblemDetails problem) => problem.Extensions["limit"] = Limit;` | `protected override void WriteDetails(IDictionary<string, object?> details) => details["limit"] = Limit;`. Same rules: not called for a 5xx, after the data of `With`, before `CustomizeProblem`, a member name such as `status` throws |
| `WriteTo` that changes `problem.Title`, `Type` or `Instance` | `CustomizeProblem<TError>((error, problem) => problem.Title = ...)` in the error mapping |
| `ResultTaskExtensions.CreatedAtAsync(task, address)` | `CreatedAtExtensions.CreatedAtAsync(task, address)`, in the extension. Called as `task.CreatedAtAsync(address)`, nothing changes |
| `[ErrorStatus]`, `ErrorMappingOptions`, `WithErrorMapping`, `ProducesError`, `CreatedAt`, `CreatedAtAsync` in one package | `[ErrorStatus]` in the core, the others in the extension. The namespace stays `Lukdrasil.Outcome` |
| Native AOT: nothing for the result types an endpoint declares | `[JsonSerializable(typeof(Result<User>))]` for each, `Result`, `Result<Created<User>>` and an error type an endpoint declares included. Without it the first request fails, every request answers 500, and the message names the line. An endpoint that returns `ToHttpResult()` needs none |
| serializing a result: "Return it from an endpoint as it is" | the message names `WithOutcome()` and `ToHttpResult()` |
