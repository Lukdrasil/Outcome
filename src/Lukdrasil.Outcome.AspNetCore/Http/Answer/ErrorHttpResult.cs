using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace Lukdrasil.Outcome;

/// <summary>Answers with the problem of an error. Tells OpenAPI about it. Made by <c>error.ToHttpResult()</c>.</summary>
public sealed class ErrorHttpResult : IResult, IEndpointMetadataProvider
{
    private readonly Error _error;

    internal ErrorHttpResult(Error error) => _error = error;

    /// <inheritdoc/>
    public Task ExecuteAsync(HttpContext httpContext) => HttpAnswer.WriteErrorAsync(_error, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) => EndpointDescription.DescribeProblem(builder);
}
