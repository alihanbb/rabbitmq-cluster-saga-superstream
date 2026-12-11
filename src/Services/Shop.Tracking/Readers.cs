using Shop.Infrastructure.Streams;

namespace Shop.Tracking;

// İki okuyucu grubu aynı super stream'i birbirinden bağımsız okur; her birinin kendi offset'i vardır.

// timeline: siparişin zaman çizelgesi. Tablo silinip offset sıfırlanırsa stream'den yeniden kurulur (replay).
public sealed class TimelineReader(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<TimelineReader> logger)
    : SuperStreamReader<TrackingDbContext>(scopes, configuration, logger, "timeline")
{
    protected override Task ProjectAsync(TrackingDbContext db, OrderEventEnvelope evt, StreamPosition position, CancellationToken ct)
    {
        db.Timeline.Add(new TimelineEntry
        {
            OrderId = evt.OrderId,
            EventType = evt.EventType,
            OccurredAt = evt.SentTime,
            Partition = position.Stream,
            Offset = position.Offset,
        });
        return Task.CompletedTask;
    }
}

// audit: tüm olayların değiştirilemez kaydı (MessageId primary key).
public sealed class AuditReader(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<AuditReader> logger)
    : SuperStreamReader<TrackingDbContext>(scopes, configuration, logger, "audit")
{
    protected override Task ProjectAsync(TrackingDbContext db, OrderEventEnvelope evt, StreamPosition position, CancellationToken ct)
    {
        db.AuditLog.Add(new AuditEntry
        {
            MessageId = evt.MessageId,
            OrderId = evt.OrderId,
            EventType = evt.EventType,
            Payload = evt.Message.GetRawText(),
            Partition = position.Stream,
            Offset = position.Offset,
            RecordedAt = DateTime.UtcNow,
        });
        return Task.CompletedTask;
    }
}
