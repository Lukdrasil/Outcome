# The library writes the problem JSON itself

An error response is written by the library with a `Utf8JsonWriter`, not by `ProblemHttpResult`, because that halves the time and memory of every error answer. The bytes must equal what `ProblemHttpResult` writes: tests compare the two under several JSON settings, and any setting the library cannot match exactly (an `IProblemDetailsService`, converters of the member types, number handling, a reference handler, polymorphism, changed member order or depth, a resolver without the problem types) leaves the response to ASP.NET, and so does a validation problem whose field errors a customization set to null. The problem is built in a buffer and reaches the response only once it is whole, so a value that fails to serialize leaves the body empty. ASP.NET does the same for a small problem but sends the start of a problem over about 4 KB before it fails.

## Consequences

- The Information log lines of `ProblemHttpResult` are not written on this path.
- A setting that changes a problem type through a resolver modifier (`ShouldSerialize`, `Get`) or a converter inside a source-generated context is not detected; such an application should register an `IProblemDetailsService` or keep the defaults.
- An application with an `IProblemDetailsService`, which `AddProblemDetails()` registers, keeps ASP.NET's writer and its slower answers. Matching it would mean copying ASP.NET's internal default writer: its Accept header check, its `traceId` key, its `CustomizeProblemDetails` hook, and the second writer that controller applications always register. The `traceId` key alone followed the naming policy in .NET 10 and is literal again in .NET 11. A servicing release could change those bytes without the library noticing.
