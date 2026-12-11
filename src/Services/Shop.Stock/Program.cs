using Shop.Infrastructure;
using Shop.Stock;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopMassTransit<StockDbContext>("stockdb", x =>
{
    x.AddConsumer<ReserveStockConsumer>().Endpoint(e => e.Name = "stock-commands");
    x.AddConsumer<ReleaseStockConsumer>().Endpoint(e => e.Name = "stock-commands");
});

var app = builder.Build();
await app.EnsureDatabaseAsync<StockDbContext>();
app.MapHealthEndpoints(); // 8080: /health (readiness), /alive (liveness)
app.Run();
