---
name: lukdrasil-outcome
description: Writing C# that uses Lukdrasil.Outcome. Use when creating an Error or your own error type, returning Result or Result<T>, validating input, chaining results, or mapping errors to HTTP in a minimal API.
---

# Lukdrasil.Outcome

An expected failure is a value: a method returns a value or an `Error`. An endpoint returns that result as it is, and the result becomes
the HTTP response. .NET 11 only. `Result`, `Result<T>` and `Error` are C# unions, and both packages use the namespace `Lukdrasil.Outcome`.

## Steps

1. **Package.** Find which project the code goes into. It decides what the code may name:

   | Project | Package | It may name |
   | --- | --- | --- |
   | domain, contracts, application: anything that returns results | `Lukdrasil.Outcome` | `Result`, `Result<T>`, `Error`, `[ErrorStatus]` |
   | a module's endpoint project, the host | `Lukdrasil.Outcome.AspNetCore`, which brings the core | also `WithOutcome`, `ToHttpResult`, `WithErrorMapping`, `ProducesError`, `CreatedAt` |

   A core-only project cannot name `HttpContext`, `ProblemDetails` or `TypedResults`. Its errors still decide their own HTTP answer with
   `[ErrorStatus]`, `WriteDetails` and `PublicError` (ERRORS.md). Done when each file you touch uses only what its project's package brings.

2. **Kind.** For each failure, pick the kind that names what went wrong. The kind fixes the status:

   | Kind | Status | Factory | More specific |
   | --- | --- | --- | --- |
   | `InvalidError` | 400 | `Error.Invalid`, `Error.Validation` | `UnprocessableError` 422, `Error.Unprocessable` |
   | `UnauthorizedError` | 401 | `Error.Unauthorized` | |
   | `ForbiddenError` | 403 | `Error.Forbidden` | |
   | `NotFoundError` | 404 | `Error.NotFound` | |
   | `ConflictError` | 409 | `Error.Conflict` | `LockedError` 423, `Error.Locked` |
   | `RateLimitError` | 429 | `Error.RateLimited` | |
   | `UnavailableError` | 503 | `Error.Unavailable` | `UpstreamError` 502, `Error.Upstream` |
   | `FailureError` | 500 | `Error.Failure` | |

   A factory takes a stable code, `AREA.REASON` in capitals, and a description. Name each error once, in a static class of its area:

   ```csharp
   public static class UserErrors
   {
       public static readonly Error NotFound = Error.NotFound("USER.NOT_FOUND", "No such user.");
       public static Error EmailTaken(string email) => Error.Conflict("USER.EMAIL_TAKEN", $"{email} is already registered.");
   }
   ```

   Done when every failure you return is one of these errors, or an error type derived from its kind.

3. **Return.** Return the value or the error itself. Both convert to the result:

   ```csharp
   public async Task<Result<User>> GetAsync(Guid id, CancellationToken ct) =>
       await users.FindAsync(id, ct) is { } user ? user : UserErrors.NotFound;
   ```

4. **Pointer.** Read the file for each branch your task reaches, before writing its code:

   - **ERRORS.md**: an error type of your own, data for the client, another status, hiding an error from the client, validating input.
   - **RESULTS.md**: returning and reading results, chaining steps, a value that may be missing, nullable results, tests.
   - **HTTP.md**: endpoints, the host, `ToHttpResult`, changing how errors are answered, OpenAPI, Native AOT.

   Done when every branch you reached is read and the code builds without new warnings.
