using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Lukdrasil.Outcome;

/// <summary>Changes how the errors of endpoints are answered.</summary>
public static class ErrorMappingExtensions
{
    /// <summary>
    /// Changes how the endpoint, or every endpoint of the group, answers errors. Only needed where the default does not fit:
    /// other status codes, your own error bodies, your own error types.
    /// </summary>
    /// <param name="builder">The endpoint or group.</param>
    /// <param name="configure">The changes.</param>
    /// <example><code>app.MapGroup("/orders").WithErrorMapping(o => o.MapStatus&lt;InvalidError&gt;(422));</code></example>
    public static TBuilder WithErrorMapping<TBuilder>(this TBuilder builder, Action<ErrorMappingOptions> configure)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        ErrorMappingOptions options = new();
        configure(options);
        return builder.WithMetadata(options);
    }

    extension(RouteHandlerBuilder endpoint)
    {
        /// <summary>Announces in OpenAPI an error the endpoint can answer with. The status code follows the error mapping.
        /// For an error with a <see cref="Error.PublicError"/> announce the public one.</summary>
        /// <example><code>app.MapGet("/orders/{id}", Find).ProducesError&lt;NotFoundError&gt;();</code></example>
        public RouteHandlerBuilder ProducesError<TError>() where TError : Error => Announce<RouteHandlerBuilder, TError>(endpoint);
    }

    extension(RouteGroupBuilder group)
    {
        /// <summary>Announces in OpenAPI an error every endpoint of the group can answer with. The status code follows the error mapping.
        /// For an error with a <see cref="Error.PublicError"/> announce the public one.</summary>
        public RouteGroupBuilder ProducesError<TError>() where TError : Error => Announce<RouteGroupBuilder, TError>(group);
    }

    // Finally: the mapping of the groups around the endpoint is known by then.
    private static TBuilder Announce<TBuilder, TError>(TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.Finally(endpoint => HttpAnswer.DescribeError(typeof(TError), endpoint));
        return builder;
    }
}
