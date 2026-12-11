using Shop.Infrastructure;
using Shop.Tracking;

var builder = WebApplication.CreateBuilder(args);
builder.AddShopDefaults();
builder.AddShopDbContext<TrackingDbContext>("trackingdb");
builder.Services.AddHostedService<TimelineReader>();
builder.Services.AddHostedService<AuditReader>();

var app = builder.Build();
await app.EnsureDatabaseAsync<TrackingDbContext>();
await OrderEventsTopology.EnsureAsync(app.Services.GetRequiredService<IConfiguration>());
app.MapHealthEndpoints(); // 8080: /health (readiness), /alive (liveness)
app.Run();
