using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Outcome;

// The answer for a result the endpoint filter got as an object. ValueInfo: null when the value is never written as JSON.
internal sealed class FilteredAnswer(IOutcome outcome, JsonTypeInfo? valueInfo) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext) => outcome.IsSuccess
        ? HttpAnswer.WriteValueAsync(outcome.Value, valueInfo, httpContext)
        : HttpAnswer.WriteErrorAsync(outcome.Error, httpContext);
}
