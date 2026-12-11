using Shop.Invoice;
using Shop.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopMassTransit<MessagingDbContext>("invoicedb",
    x => x.AddConsumer<InvoiceConsumer>().Endpoint(e => e.Name = "invoice-commands"));

var app = builder.Build();
await app.EnsureDatabaseAsync<MessagingDbContext>();
app.MapHealthEndpoints(); // 8080: /health (readiness), /alive (liveness)
app.Run();
