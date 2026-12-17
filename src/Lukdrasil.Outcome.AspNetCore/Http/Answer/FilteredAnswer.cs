using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Outcome;

// The answer for a result the endpoint filter got as an object. Value: null when the value is never written as JSON.
internal sealed class FilteredAnswer(IOutcome outcome, JsonTypeInfo? value) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext) => outcome.IsSuccess
        ? HttpAnswer.WriteValueAsync(outcome.Value, value, httpContext)
        : HttpAnswer.WriteErrorAsync(outcome.Error, httpContext);
}
