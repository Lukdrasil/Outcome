using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Lukdrasil.Outcome;

// What OpenAPI learns about the responses of an endpoint that returns a result or an error.
internal static class EndpointDescription
{
    private static readonly MethodInfo _populate =
        typeof(EndpointDescription).GetMethod(nameof(Populate), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Describes the success response to OpenAPI, and says that any other response is a problem.</summary>
    public static void Describe<T>(MethodInfo method, EndpointBuilder endpoint) => Describe(typeof(T), method, endpoint);

    /// <inheritdoc cref="Describe{T}"/>
    public static void Describe(Type valueType, MethodInfo method, EndpointBuilder endpoint)
    {
        if (valueType == typeof(Unit))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status204NoContent, typeof(void)));
        }
        else if (typeof(IEndpointMetadataProvider).IsAssignableFrom(valueType) && !valueType.IsInterface)
        {
            PopulateFrom(valueType, method, endpoint);
        }
        else if (!typeof(IResult).IsAssignableFrom(valueType))
        {
            endpoint.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, valueType, ["application/json"]));
        }

        DescribeProblem(endpoint);
    }

    /// <summary>Says to OpenAPI that any response not listed is a problem.</summary>
    // It shows as application/json: ASP.NET would add a content type given here to the success response as well.
    public static void DescribeProblem(EndpointBuilder endpoint)
    {
        // Without reflection, as under native AOT, every error would answer 500: fail when the endpoints are built instead.
        if (!JsonSerializer.IsReflectionEnabledByDefault &&
            endpoint.ApplicationServices.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions.TryGetTypeInfo(typeof(ProblemDetails), out _) == false)
        {
            throw new InvalidOperationException(
                $"The JSON options cannot write {nameof(ProblemDetails)}, so errors cannot be answered. Call builder.Services.AddProblemDetails(), "
                + $"or put {nameof(ProblemDetails)} and {nameof(HttpValidationProblemDetails)} in your JsonSerializerContext.");
        }

        endpoint.Metadata.Add(new ProducesDefaultResponseTypeAttribute(typeof(ProblemDetails)));
    }

    /// <summary>Announces the status of an error to OpenAPI, after the mapping of the groups and the application is known.</summary>
    public static void DescribeError(Type errorType, EndpointBuilder endpoint)
    {
        int status = ErrorMapping.Of(endpoint).StatusOf(errorType);
        Type body = ProblemResponse.ListsFields(status, errorType) ? typeof(HttpValidationProblemDetails) : typeof(ProblemDetails);

        // Two errors can share a status. The body with the fields describes a problem without them as well.
        IProducesResponseTypeMetadata? announced = endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().FirstOrDefault(m => m.StatusCode == status);
        if (announced is not null)
        {
            if (body != typeof(HttpValidationProblemDetails) || announced.Type != typeof(ProblemDetails))
            {
                return;
            }

            endpoint.Metadata.Remove(announced);
        }

        endpoint.Metadata.Add(new ProducesResponseTypeMetadata(status, body, ["application/problem+json"]));
    }

    // Native AOT has the shared code of Populate for every class, such as the TypedResults. Code for a struct is only made at run time.
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Populate puts no requirements on its type argument.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "A struct is only taken when dynamic code is supported.")]
    private static void PopulateFrom(Type type, MethodInfo method, EndpointBuilder endpoint)
    {
        if (!type.IsValueType || RuntimeFeature.IsDynamicCodeSupported)
        {
            _populate.MakeGenericMethod(type).Invoke(null, [method, endpoint]);
        }
    }

    private static void Populate<T>(MethodInfo method, EndpointBuilder endpoint) where T : IEndpointMetadataProvider =>
        T.PopulateMetadata(method, endpoint);
}
