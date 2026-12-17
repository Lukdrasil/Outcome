# Errors

An error has a `Code` and a `Description`. For a 4xx the client gets both in a problem details body, with the code as its `title`. For a 5xx
the client gets the code only, and the description goes to the log, so it may name hosts, paths or tables.

A named factory error (SKILL.md, step 2) covers most failures. An error type of your own fits an error that carries data the code reads back,
or that says itself what the client gets.

## Data for the client

```csharp
return Error.RateLimited("ORDER.QUOTA", "Too many pieces.").With("limit", 10);
```

The response carries the data next to the code, except for a 5xx. A name of a problem member (`type`, `title`, `status`, `detail`,
`instance`, `errors`, `errorCodes`, in any case) throws.

## Your own error type

Derive a `sealed record` from the kind the error belongs to. It gets the status of that kind, and every `switch` over `Error` already covers
it. Three optional members say what the client gets, and all three work in a project that references only the core:

```csharp
// A kind of rate limit, so 429. The limit goes to the client next to the code.
public sealed record QuotaExceeded(int Limit)
    : RateLimitError("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["limit"] = Limit;
}

// Not found for good: 410 instead of the 404 of its kind.
[ErrorStatus(410)]
public sealed record Discontinued(string Replacement) : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.");

// The client gets OrderErrors.NotFound; the log gets this error with the id.
public sealed record OtherCustomersOrder(int Id) : ForbiddenError("ORDER.OTHER_CUSTOMER", $"Order {Id} belongs to somebody else.")
{
    protected override Error PublicError => OrderErrors.NotFound;
}
```

- A property reaches the client only through `WriteDetails`. It runs after the data of `With`, never for a 5xx, and refuses the problem
  member names above.
- `[ErrorStatus]` takes 400 to 599 and applies to derived types too.
- `PublicError` replaces the error everywhere but in the log: its status, its body, and the rules for its kind.
- To change the `title` or `type` of the problem, use `CustomizeProblem` (HTTP.md).
- `new NotFoundError(code, description)` gives the case itself where its type matters; the factories give an `Error`. `error with { Code = ... }`
  copies an error.

## Validating input

```csharp
public static Result<string> CheckName(string name) =>
    string.IsNullOrWhiteSpace(name) ? Error.Validation("name", "Required.", "NAME.REQUIRED") : name;

public static Result<string> CheckEmail(string email) =>
    email.Contains('@') ? email : Error.Validation("email", "Not an e-mail address.", "EMAIL.INVALID");

// Both checks run; the client gets the field errors of both at once.
public static Result<NewUser> Validate(RegisterUser request) =>
    Result.Combine(CheckName(request.Name), CheckEmail(request.Email), (name, email) => new NewUser(name, email));
```

- `Error.Validation(field, message, code)` rejects one field, with an optional code. The response lists messages per field in `errors`, and
  the codes in `errorCodes`.
- `Result.Combine` makes one value from 2 to 4 results. `Result.Combine(first, second)` does it for results without a value, and
  `Result.Combine(results)` turns a collection of `Result<T>` into a `Result<IReadOnlyList<T>>`. A `Result` among results with a value goes
  in as `(Result<Unit>)check`.
- `Combine` merges the errors of `Error.Validation`. A single error comes out as it went in. Among several, the first other error wins: one
  without fields, or an error type of your own, even one derived from `InvalidError`.
- A validator's failures become one error:

```csharp
if (!outcome.IsValid)
{
    return Error.Validation(outcome.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorMessage, e.ErrorCode)));
}
```

- Attributes on a request type that the `AddValidation()` of ASP.NET Core checks answer before the handler runs, and the error mapping does not
  apply to that response.
