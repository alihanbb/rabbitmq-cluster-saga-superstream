using Shop.Payment;
using Shop.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopMassTransit<MessagingDbContext>("paymentdb", x =>
{
    x.AddConsumer<ProcessPaymentConsumer>().Endpoint(e => e.Name = "payment-commands");
    x.AddConsumer<RefundPaymentConsumer>().Endpoint(e => e.Name = "payment-commands");
});

var app = builder.Build();
await app.EnsureDatabaseAsync<MessagingDbContext>();
app.MapHealthEndpoints(); // 8080: /health (readiness), /alive (liveness)
app.Run();
