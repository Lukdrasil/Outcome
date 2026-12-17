using Lukdrasil.Outcome;

using Shop;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddSingleton<OrderService>();

// Rules for the whole application. Leave this out and the defaults apply.
builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus<InvalidError>(StatusCodes.Status422UnprocessableEntity));

WebApplication app = builder.Build();
app.MapOpenApi();
app.MapGroup("").WithOutcome().MapOrders();
app.Run();
