using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace Lukdrasil.Results;

/// <summary>Turns on the automatic mapping of returned results.</summary>
public static class ResultMappingExtensions
{
    /// <summary>
    /// Lets the endpoint, or every endpoint of the group, return <see cref="Result"/>, <see cref="Result{T}"/> or
    /// <see cref="Result{T, TError}"/>. The response and its OpenAPI description follow from the return type.
    /// </summary>
    /// <param name="builder">The endpoint or group.</param>
    /// <param name="configure">Changes how errors are answered.</param>
    /// <example><code>RouteGroupBuilder api = app.MapGroup("/api").WithResultMapping();</code></example>
    public static TBuilder WithResultMapping<TBuilder>(this TBuilder builder, Action<ResultMappingOptions>? configure = null)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ResultMappingOptions options = new();
        configure?.Invoke(options);

        builder.WithMetadata(options);
        builder.AddEndpointFilterFactory((context, next) => ResultTypeOf(context.MethodInfo) is null
            ? next
            : async invocation => await next(invocation) is var returned && returned is IOutcome outcome
                ? ResultHttpExtensions.ToHttpResult(outcome)
                : returned);
        builder.Finally(Describe);
        return builder;
    }

    private static void Describe(EndpointBuilder endpoint)
    {
        if (endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault() is not { } method || ResultTypeOf(method) is not { } resultType)
        {
            return;
        }

        (Type valueType, Type errorType) = TypesOf(resultType);
        if (!typeof(Error).IsAssignableFrom(errorType)
            && !endpoint.Metadata.OfType<ResultMappingOptions>().Any(o => o.Handles(errorType)))
        {
            throw new InvalidOperationException($"{endpoint.DisplayName}: {ErrorHttpResult.MissingHandler(errorType)}");
        }

        // ASP.NET describes the return type as a 200 with the result itself as the body. Replace that one entry. It is gone
        // when a nested group has been here already.
        IProducesResponseTypeMetadata? inferred =
            endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().FirstOrDefault(m => m.Type == resultType);
        if (inferred is null)
        {
            return;
        }

        int position = endpoint.Metadata.IndexOf(inferred);
        endpoint.Metadata.RemoveAt(position);
        if (endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Any(m => m.StatusCode is >= 200 and < 300))
        {
            return;
        }

        if (valueType == typeof(Unit))
        {
            endpoint.Metadata.Insert(position, new ProducesResponseTypeMetadata(StatusCodes.Status204NoContent, typeof(void)));
        }
        else if (typeof(IEndpointMetadataProvider).IsAssignableFrom(valueType) && !valueType.IsInterface)
        {
            _populate.MakeGenericMethod(valueType).Invoke(null, [method, endpoint]);
        }
        else if (!typeof(IResult).IsAssignableFrom(valueType))
        {
            endpoint.Metadata.Insert(position, new ProducesResponseTypeMetadata(StatusCodes.Status200OK, valueType, ["application/json"]));
        }
    }

    private static readonly MethodInfo _populate =
        typeof(ResultMappingExtensions).GetMethod(nameof(Populate), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void Populate<T>(MethodInfo method, EndpointBuilder endpoint) where T : IEndpointMetadataProvider =>
        T.PopulateMetadata(method, endpoint);

    private static Type? ResultTypeOf(MethodInfo method)
    {
        Type type = method.ReturnType;
        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>)))
        {
            type = type.GetGenericArguments()[0];
        }

        return typeof(IOutcome).IsAssignableFrom(type) ? type : null;
    }

    private static (Type Value, Type Error) TypesOf(Type resultType) => resultType.GetGenericArguments() switch
    {
        [var value, var error] => (value, error),
        [var value] => (value, typeof(Error)),
        _ => (typeof(Unit), typeof(Error)),
    };
}
