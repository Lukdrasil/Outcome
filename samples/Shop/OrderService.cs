using System.Collections.Concurrent;

using Lukdrasil.Outcome;

namespace Shop;

/// <summary>Knows nothing about HTTP: returns values and errors.</summary>
public sealed class OrderService
{
    private const int Quota = 10;
    private const int SomebodyElsesId = 3;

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
        from order in Result.Combine(CheckProduct(request.Product), CheckQuantity(request.Quantity), (product, quantity) => new Order(0, product, quantity))
        from _ in CheckQuota(order)
        from __ in CheckStock(order.Product)
        from saved in SaveAsync(order)
        select saved;

    public Task<Result> CancelAsync(int id) => FindAsync(id)
        .EnsureAsync(order => !order.IsShipped, OrderErrors.Shipped)
        .BindAsync(order => _orders.TryRemove(order.Id, out _) ? Result.Success() : OrderErrors.NotFound);

    public Result<int> CheckStock(string product) => product == "desk" ? new Discontinued("lamp") : 12;

    private static Result CheckQuota(Order order) => order.Quantity > Quota ? new QuotaExceeded(Quota) : Result.Success();

    private async Task<Result<Order>> SaveAsync(Order order)
    {
        await Task.Yield();
        order = order with { Id = _orders.Count + 1 };
        _orders[order.Id] = order;
        return order;
    }

    private static Result<string> CheckProduct(string product) =>
        string.IsNullOrWhiteSpace(product) ? Error.Validation("product", "Required.") : product;

    private static Result<int> CheckQuantity(int quantity) =>
        quantity < 1 ? Error.Validation("quantity", "Must be positive.") : quantity;
}
