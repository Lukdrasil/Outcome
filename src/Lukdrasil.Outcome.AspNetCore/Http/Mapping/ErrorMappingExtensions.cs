using Microsoft.AspNetCore.Builder;

namespace Lukdrasil.Outcome;

/// <summary>Changes how the errors of endpoints are answered.</summary>
public static partial class ErrorMappingExtensions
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
}
