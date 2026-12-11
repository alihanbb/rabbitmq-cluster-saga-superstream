using Shop.Infrastructure;
using Shop.Shipping;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopMassTransit<MessagingDbContext>("shippingdb",
    x => x.AddConsumer<ShippingConsumer>().Endpoint(e => e.Name = "shipping-commands"));

var app = builder.Build();
await app.EnsureDatabaseAsync<MessagingDbContext>();
app.MapHealthEndpoints(); // 8080: /health (readiness), /alive (liveness)
app.Run();
