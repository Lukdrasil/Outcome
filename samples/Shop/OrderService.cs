using System.Collections.Concurrent;

using Lukdrasil.Results;

namespace Shop;

/// <summary>Knows nothing about HTTP: returns values and errors.</summary>
public sealed class OrderService
{
    private const int Quota = 10;

    private readonly ConcurrentDictionary<int, Order> _orders = new() { [1] = new(1, "lamp", 2), [2] = new(2, "desk", 1, IsShipped: true) };

    public async Task<Result<Order>> FindAsync(int id)
    {
        await Task.Yield();
        return _orders.TryGetValue(id, out Order? order) ? order : OrderErrors.NotFound;
    }

    public async Task<Result<Order>> PlaceAsync(PlaceOrder request)
    {
        Result valid = Result.Combine(CheckProduct(request.Product), CheckQuantity(request.Quantity));
        if (valid is Error error)
        {
            return error;
        }

        if (request.Quantity > Quota)
        {
            return new QuotaExceeded(Quota);
        }

        await Task.Yield();
        Order order = new(_orders.Count + 1, request.Product, request.Quantity);
        _orders[order.Id] = order;
        return order;
    }

    public async Task<Result> CancelAsync(int id)
    {
        Result<Order> open = (await FindAsync(id)).Ensure(order => !order.IsShipped, OrderErrors.Shipped);
        return open.Bind(order => _orders.TryRemove(order.Id, out _) ? Result.Success() : OrderErrors.NotFound);
    }

    public Result<int, StockError> CheckStock(string product) => product switch
    {
        "lamp" => 12,
        "desk" => (StockError)new SoldOut(3),
        _ => (StockError)new Discontinued("lamp"),
    };

    private static Result CheckProduct(string product) =>
        string.IsNullOrWhiteSpace(product) ? Error.Validation("product", "Required.") : Result.Success();

    private static Result CheckQuantity(int quantity) =>
        quantity < 1 ? Error.Validation("quantity", "Must be positive.") : Result.Success();
}
