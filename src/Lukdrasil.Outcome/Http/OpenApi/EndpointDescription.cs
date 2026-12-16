using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;

namespace Lukdrasil.Outcome;

// What OpenAPI learns about the responses of an endpoint that returns a result or an error.
internal static class EndpointDescription
{
    private static readonly MethodInfo _populate =
        typeof(EndpointDescription).GetMethod(nameof(Populate), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Describes the success response to OpenAPI, and says that any other response is a problem.</summary>
    public static void Describe<T>(MethodInfo method, EndpointBuilder endpoint)
    {
        if (typeof(T) == typeof(Unit))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status204NoContent, typeof(void)));
        }
        else if (typeof(IEndpointMetadataProvider).IsAssignableFrom(typeof(T)) && !typeof(T).IsInterface)
        {
            _populate.MakeGenericMethod(typeof(T)).Invoke(null, [method, endpoint]);
        }
        else if (!typeof(IResult).IsAssignableFrom(typeof(T)))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(T), ["application/json"]));
        }

        DescribeProblem(endpoint);
    }

    /// <summary>Says to OpenAPI that any response not listed is a problem.</summary>
    // It shows as application/json: ASP.NET would add a content type given here to the success response as well.
    public static void DescribeProblem(EndpointBuilder endpoint) =>
        endpoint.Metadata.Add(new ProducesDefaultResponseTypeAttribute(typeof(ProblemDetails)));

    /// <summary>Announces the status of an error to OpenAPI, after the mapping of the groups and the application is known.</summary>
    public static void DescribeError(Type errorType, EndpointBuilder endpoint)
    {
        int status = ErrorMapping.Of(endpoint).StatusOf(errorType);
        // Two errors can share a status.
        if (!endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Any(m => m.StatusCode == status))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(status, typeof(ProblemDetails), ["application/problem+json"]));
        }
    }

    private static void Populate<T>(MethodInfo method, EndpointBuilder endpoint) where T : IEndpointMetadataProvider =>
        T.PopulateMetadata(method, endpoint);
}
