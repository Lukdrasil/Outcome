using Microsoft.AspNetCore.Builder;

namespace Lukdrasil.Outcome;

/// <summary>Makes endpoints answer with the results they return.</summary>
public static class OutcomeEndpointExtensions
{
    /// <summary>
    /// Makes every endpoint of the group, or the endpoint, that returns a <see cref="Result"/>, a <see cref="Result{T}"/> or an
    /// <see cref="Error"/> answer with it: the value, 204 without one, or the problem of the error. Map the endpoints of the application
    /// into one such group. Endpoints that return anything else are left as they are.
    /// </summary>
    /// <param name="builder">The group or endpoint.</param>
    /// <example><code>RouteGroupBuilder api = app.MapGroup("").WithOutcome();</code></example>
    public static TBuilder WithOutcome<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Add(OutcomeEndpoint.Answer);
        builder.Finally(OutcomeEndpoint.RemoveResultAsBody);
        return builder;
    }
}
