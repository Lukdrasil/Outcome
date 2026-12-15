using Lukdrasil.Outcome;

namespace Shop;

public static class OrderEndpoints
{
    // No mapping here: what the client gets is said by the errors themselves.
    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder orders = app.MapGroup("/orders");

        orders.MapGet("/{id:int}", (int id, OrderService service) => service.FindAsync(id));

        orders.MapPost("/", (PlaceOrder request, OrderService service) =>
            service.PlaceAsync(request).CreatedAtAsync(order => $"/orders/{order.Id}"));

        orders.MapDelete("/{id:int}", (int id, OrderService service) => service.CancelAsync(id));

        // OpenAPI documents a problem for every endpoint. Announce an error only where the client needs the exact status.
        orders.MapGet("/stock/{product}", (string product, OrderService service) => service.CheckStock(product))
            .ProducesError<Discontinued>();
    }
}
