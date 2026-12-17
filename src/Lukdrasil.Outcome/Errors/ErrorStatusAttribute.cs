namespace Lukdrasil.Outcome;

/// <summary>
/// The status errors of this type, and types derived from it, answer with. Only needed when the one of their kind does not fit.
/// <c>ErrorMappingOptions.MapStatus</c> of Lukdrasil.Outcome.AspNetCore for this very type overrides it; for its kind it does not.
/// </summary>
/// <param name="statusCode">The status code, 400 to 599. Another one fails the first answer or OpenAPI description of the type.</param>
/// <example><code>[ErrorStatus(410)] public sealed record Discontinued() : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.");</code></example>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ErrorStatusAttribute(int statusCode) : Attribute
{
    /// <summary>The status code.</summary>
    public int StatusCode { get; } = statusCode;

    internal static int Checked(int statusCode)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(statusCode, 400);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(statusCode, 599);
        return statusCode;
    }
}
