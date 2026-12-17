using System.Collections.Concurrent;

using Lukdrasil.Outcome;

namespace Shop;

/// <summary>Knows nothing about HTTP: returns values and errors.</summary>
public sealed class OrderService
{
    private const int Quota = 10;
    private const int SomebodyElsesId = 3;

    private int _lastId = 3;

    private readonly ConcurrentDictionary<int, Order> _orders = new()
    {
        [1] = new(1, "lamp", 2),
        [2] = new(2, "desk", 1, IsShipped: true),
        [SomebodyElsesId] = new(SomebodyElsesId, "lamp", 1),
    };

    public async Task<Result<Order>> FindAsync(int id)
    {
        await Task.Yield();
        return !_orders.TryGetValue(id, out Order? order) ? OrderErrors.NotFound
            : id == SomebodyElsesId ? new OtherCustomersOrder(id)
            : order;
    }

    // Steps that can fail, one after another. The first failure ends the method.
    public Task<Result<Order>> PlaceAsync(PlaceOrder request) =>
        from valid in Result.Combine(CheckProduct(request.Product), CheckQuantity(request.Quantity), (product, quantity) => new PlaceOrder(product, quantity))
        from _ in CheckQuota(valid.Quantity)
        from __ in CheckStock(valid.Product)
        from order in SaveAsync(valid)
        select order;

    public Task<Result> CancelAsync(int id) => FindAsync(id)
        .EnsureAsync(order => !order.IsShipped, OrderErrors.Shipped)
        .BindAsync(order => _orders.TryRemove(order.Id, out _) ? Result.Success() : OrderErrors.NotFound);

    public Result<int> CheckStock(string product) => product == "desk" ? new Discontinued("lamp") : 12;

    private static Result CheckQuota(int quantity) => quantity > Quota ? new QuotaExceeded(Quota) : Result.Success();

    private async Task<Result<Order>> SaveAsync(PlaceOrder request)
    {
        await Task.Yield();
        Order order = new(Interlocked.Increment(ref _lastId), request.Product, request.Quantity);
        _orders[order.Id] = order;
        return order;
    }

    private static Result<string> CheckProduct(string product) =>
        string.IsNullOrWhiteSpace(product) ? Error.Validation("product", "Required.") : product;

    private static Result<int> CheckQuantity(int quantity) =>
        quantity < 1 ? Error.Validation("quantity", "Must be positive.") : quantity;
}
