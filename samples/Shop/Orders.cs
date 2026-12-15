using Lukdrasil.Outcome;

using Microsoft.AspNetCore.Mvc;

namespace Shop;

public sealed record Order(int Id, string Product, int Quantity, bool IsShipped = false);

public sealed record PlaceOrder(string Product, int Quantity);

/// <summary>Every error the orders can end with, in one place.</summary>
public static class OrderErrors
{
    public static readonly Error NotFound = Error.NotFound("ORDER.NOT_FOUND", "No such order.");
    public static readonly Error Shipped = Error.Locked("ORDER.SHIPPED", "The order is already on its way.");
}

/// <summary>A kind of rate limit, so it answers 429. The limit goes to the client as data.</summary>
public sealed record QuotaExceeded(int Limit)
    : RateLimitError("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.")
{
    protected override void WriteTo(ProblemDetails problem) => problem.Extensions["limit"] = Limit;
}

/// <summary>Not found for good: 410 instead of the 404 of its kind.</summary>
[ErrorStatus(StatusCodes.Status410Gone)]
public sealed record Discontinued(string Replacement) : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.")
{
    protected override void WriteTo(ProblemDetails problem) => problem.Extensions["replacement"] = Replacement;
}

/// <summary>The client must not learn that the order exists. The log says what happened.</summary>
public sealed record OtherCustomersOrder(int Id) : ForbiddenError("ORDER.OTHER_CUSTOMER", $"Order {Id} belongs to somebody else.")
{
    protected override Error PublicError => OrderErrors.NotFound;
}
