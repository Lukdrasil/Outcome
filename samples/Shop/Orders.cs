using Lukdrasil.Results;

namespace Shop;

public sealed record Order(int Id, string Product, int Quantity, bool IsShipped = false);

public sealed record PlaceOrder(string Product, int Quantity);

/// <summary>Every error the orders can end with, in one place.</summary>
public static class OrderErrors
{
    public static readonly Error NotFound = Error.NotFound("ORDER.NOT_FOUND", "No such order.");
    public static readonly Error Shipped = Error.Locked("ORDER.SHIPPED", "The order is already on its way.");
}

/// <summary>An error that carries data.</summary>
public sealed record QuotaExceeded(int Limit)
    : Error("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.", ErrorKind.TooManyRequests);

public sealed record SoldOut(int DaysToRestock);

public sealed record Discontinued(string Replacement);

/// <summary>A closed set of outcomes for callers that must react to each of them.</summary>
public union StockError(SoldOut, Discontinued);
