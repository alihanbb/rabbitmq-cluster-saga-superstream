using Shop.Infrastructure;
using Shop.Support;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopMassTransit<MessagingDbContext>("supportdb",
    x => x.AddConsumer<SupportConsumer>().Endpoint(e => e.Name = "support-commands"));

var app = builder.Build();
await app.EnsureDatabaseAsync<MessagingDbContext>();
app.MapHealthEndpoints(); // 8080: /health (readiness), /alive (liveness)
app.Run();
