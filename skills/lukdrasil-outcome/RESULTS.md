# Results

## Returning

`Result<T>` holds a value or an `Error`, `Result` a success or an `Error`. Return the value, `Result.Success()` or the error: each converts
implicitly. The factories return `Error`, so both branches of a conditional have one type:

```csharp
public Result<User> Rename(User user, string name) =>
    string.IsNullOrWhiteSpace(name) ? Error.Validation("name", "Required.") : user with { Name = name };

public Result Remove(User user) =>
    user.IsAdmin ? Error.Forbidden("USER.ADMIN", "An administrator cannot be removed.") : Result.Success();
```

- A result is a struct, and its default value is a failure. Give every path a value or an error.
- `Result<T>?` is a `Nullable<Result<T>>`: read it through `.Value`, and write `(Result<T>?)null` in a conditional.
- `Result<Error>` is a success whose value is an error. A result without a value is `Result`.
- A failure that carries data rather than an error, such as a list of refused rows, is a union of your own:
  `union Import(Report, Refusals);`. A generic one needs `where T : notnull`.
- A result inside another object does not serialize to JSON. Serialize the value or the error.

## Reading

```csharp
public static Result<string> Greet(Result<User> found, Result allowed)
{
    if (!found.TryGetValue(out User? user, out Error? error))
    {
        return error;
    }

    if (allowed.IsFailure(out error))
    {
        return error;
    }

    return $"Hello, {user.Name}.";
}

public static string Describe(Result<User> result) => result switch
{
    User user => user.Name,
    NotFoundError => "nobody",
    Error error => error.Description,
};
```

- `TryGetValue` reads a `Result<T>`, `IsFailure` a `Result`, or a `Result<T>` when only the error matters. A later check reuses the name
  with `out error`.
- `.Value` throws on a failure and `.Error` on a success, so read through `TryGetValue`, `IsFailure` or a `switch`.
- A `switch` over a result needs no default arm: the cases are the value type and the error cases. A success whose value is `null`, as in a
  `Result<string?>`, matches no type pattern: give it a `null =>` arm.
- `result == error` asks whether the result failed with that error. `result == null` and `result == default` are false. Compare with
  `default(Result<User>)`.

## A value that may be missing

`users.Find(id).ToResult(UserErrors.NotFound)` turns a `T?` into a `Result<T>`, and `ToResultAsync` does the same for a `Task<T?>`.

## Chaining

The first failure ends the chain. A step can be synchronous or a task, with a value or without:

```csharp
public Task<Result<Order>> PlaceAsync(PlaceOrder request) =>
    from customer in FindCustomerAsync(request.CustomerId)   // Task<Result<Customer>>
    from _ in CheckQuota(customer, request.Quantity)         // Result
    from order in SaveAsync(customer, request)               // Task<Result<Order>>
    select order;

public Task<Result> CancelAsync(int id) => FindAsync(id)
    .EnsureAsync(order => !order.IsShipped, OrderErrors.Shipped)
    .BindAsync(order => DeleteAsync(order.Id));
```

The query fits steps that need several earlier values. A query with a task in it is a task. Name a second step without a value `__`.

| Step | What it does with a success |
| --- | --- |
| `Map` | changes the value |
| `Bind` | runs the next operation, which can fail |
| `Ensure` | fails with the given error when the value does not meet a condition, or with the error of a check that returns a `Result`; the value stays |
| `Tap` | runs an action with the value, for logging and the like |
| `WithoutValue` | drops the value; `Result<T>` only |
| `Match` | ends the chain with one function for the value and one for the error |

`MapError` changes the error and `TapError` sees it.

Each step has an `Async` form that returns a task. It takes asynchronous work, or continues a `Task<Result<T>>`, so one `await` covers the
whole chain. An asynchronous action goes to `TapAsync`; `Tap(async ...)` does not compile. A `ValueTask<Result<T>>` needs `.AsTask()` before
the first step.

## Tests

- An error is a record: two are equal when type, code, description and data are. `Assert.Equal(UserErrors.NotFound, result.Error)` works.
- An exact type check such as `Assert.IsType<InvalidError>(result.Error)` fails for a derived error, `UnprocessableError` included. Check
  assignability or the code.
