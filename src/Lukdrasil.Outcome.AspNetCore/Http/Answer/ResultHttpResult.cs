using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace Lukdrasil.Outcome;

/// <summary>
/// Answers with a result: the value, 204 without one, or the problem of the error. Tells OpenAPI about both. Made by
/// <c>result.ToHttpResult()</c>.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
public sealed class ResultHttpResult<T> : IResult, IEndpointMetadataProvider
{
    private readonly Result<T> _result;

    internal ResultHttpResult(Result<T> result) => _result = result;

    /// <inheritdoc/>
    public Task ExecuteAsync(HttpContext httpContext) => _result.TryGetValue(out T? value, out Error? error)
        ? HttpAnswer.WriteValueAsync(value, null, httpContext)
        : HttpAnswer.WriteErrorAsync(error, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) =>
        EndpointDescription.Describe<T>(method, builder);
}
