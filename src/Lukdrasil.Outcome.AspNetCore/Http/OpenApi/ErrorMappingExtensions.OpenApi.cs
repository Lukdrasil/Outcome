using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Lukdrasil.Outcome;

public static partial class ErrorMappingExtensions
{
    extension(RouteHandlerBuilder endpoint)
    {
        /// <summary>Announces in OpenAPI an error the endpoint can answer with. The status code follows the error mapping.
        /// For an error with a <see cref="Error.PublicError"/> announce the public one, or the original when it has a MapStatus of its own.</summary>
        /// <example><code>app.MapGet("/orders/{id}", Find).ProducesError&lt;NotFoundError&gt;();</code></example>
        public RouteHandlerBuilder ProducesError<TError>() where TError : Error => Announce<RouteHandlerBuilder, TError>(endpoint);
    }

    extension(RouteGroupBuilder group)
    {
        /// <summary>Announces in OpenAPI an error every endpoint of the group can answer with. The status code follows the error mapping.
        /// For an error with a <see cref="Error.PublicError"/> announce the public one, or the original when it has a MapStatus of its own.</summary>
        public RouteGroupBuilder ProducesError<TError>() where TError : Error => Announce<RouteGroupBuilder, TError>(group);
    }

    // Finally: the mapping of the groups around the endpoint is known by then.
    private static TBuilder Announce<TBuilder, TError>(TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.Finally(endpoint => EndpointDescription.DescribeError(typeof(TError), endpoint));
        return builder;
    }
}
