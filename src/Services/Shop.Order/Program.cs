using MassTransit;
using Microsoft.EntityFrameworkCore;
using Quartz;
using Shop.Contracts;
using Shop.Order;
using Shop.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();

builder.Services.AddQuartz(q =>
{
    q.SchedulerName = "order-scheduler"; // tüm kopyalarda aynı ad = aynı cluster
    q.SchedulerId = "AUTO";              // her kopyaya ayrı instance id
    q.UsePersistentStore(s =>
    {
        s.UsePostgres(builder.Configuration.GetConnectionString("orderdb")!);
        s.UseSystemTextJsonSerializer();
        s.UseClustering(c =>
        {
            c.CheckinInterval = TimeSpan.FromSeconds(5);
            c.CheckinMisfireThreshold = TimeSpan.FromSeconds(15);
        });
    });
});
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

builder.AddShopMassTransit<OrderDbContext>("orderdb", x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .EntityFrameworkRepository(r =>
        {
            r.ConcurrencyMode = ConcurrencyMode.Optimistic;
            r.ExistingDbContext<OrderDbContext>();
            r.UsePostgres();
        })
        .Endpoint(e => e.Name = "order-saga");

    x.AddPublishMessageScheduler();
    x.AddQuartzConsumers();
}, (_, cfg) => cfg.UsePublishMessageScheduler());

var app = builder.Build();

await app.EnsureDatabaseAsync<OrderDbContext>();
await QuartzSchema.EnsureAsync(app);
await OrderEventsTopology.EnsureAsync(app.Configuration);

app.MapHealthEndpoints();

app.MapPost("/orders", async (SubmitOrderRequest request, OrderDbContext db, IPublishEndpoint publish) =>
{
    var orderId = NewId.NextGuid();
    await publish.Publish(new OrderSubmitted(orderId, request.ProductId, request.Quantity, request.Amount, request.TestScenario));
    await db.SaveChangesAsync();
    return Results.Accepted($"/orders/{orderId}", new { orderId });
});

app.MapGet("/orders/{id:guid}", async (Guid id, OrderDbContext db) =>
    await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.CorrelationId == id) is { } order
        ? Results.Ok(new
        {
            orderId = order.CorrelationId,
            status = order.CurrentState,
            order.PaymentId,
            order.InvoiceNo,
            order.TrackingNo,
            order.Reason,
            order.History,
        })
        : Results.NotFound(new { message = "Sipariş bulunamadı (saga henüz başlamamış olabilir)" }));

app.Run();

record SubmitOrderRequest(string ProductId, int Quantity, decimal Amount, string? TestScenario);
