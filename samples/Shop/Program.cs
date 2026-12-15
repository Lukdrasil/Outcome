using Lukdrasil.Results;

using Shop;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddSingleton<OrderService>();

// Rules for the whole application. Leave this out and the defaults apply.
builder.Services.Configure<ErrorMappingOptions>(o => o
    .MapStatus(ErrorKind.Invalid, StatusCodes.Status422UnprocessableEntity)
    .CustomizeProblem<LockedError>((_, problem) => problem.Status = StatusCodes.Status423Locked));

WebApplication app = builder.Build();
app.MapOpenApi();
app.MapOrders();
app.Run();
