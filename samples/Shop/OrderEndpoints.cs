using Lukdrasil.Outcome;

namespace Shop;

public static class OrderEndpoints
{
    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder orders = app.MapGroup("/orders").WithErrorMapping(MapErrors);

        orders.MapGet("/{id:int}", (int id, OrderService service) => service.FindAsync(id))
            .ProducesError<NotFoundError>();

        orders.MapPost("/", (PlaceOrder request, OrderService service) =>
                service.PlaceAsync(request).CreatedAtAsync(order => $"/orders/{order.Id}"))
            .ProducesError<InvalidError>().ProducesError<QuotaExceeded>();

        orders.MapDelete("/{id:int}", (int id, OrderService service) => service.CancelAsync(id))
            .ProducesError<NotFoundError>().ProducesError<LockedError>();

        orders.MapGet("/stock/{product}", (string product, OrderService service) => service.CheckStock(product));
    }

    // What is special about the errors of this module, in one method.
    private static void MapErrors(ErrorMappingOptions errors) => errors
        .CustomizeProblem<QuotaExceeded>((error, problem) => problem.Extensions["limit"] = error.Limit)
        .OnError<StockError>(error => error switch
        {
            SoldOut soldOut => TypedResults.Conflict(soldOut),
            Discontinued discontinued => TypedResults.NotFound(discontinued),
        });
}
