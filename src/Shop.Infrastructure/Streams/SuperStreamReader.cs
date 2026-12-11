using System.Buffers;
using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Stream.Client;
using RabbitMQ.Stream.Client.Reliable;
namespace Shop.Infrastructure.Streams;
public readonly record struct StreamPosition(string Stream, long Offset);
public abstract class SuperStreamReader<TDbContext>(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger logger,
    string reference) : BackgroundService
    where TDbContext : DbContext
{
    private static readonly ActivitySource Source = new(Extensions.ShopTelemetry);
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    protected abstract Task ProjectAsync(TDbContext db, OrderEventEnvelope evt, StreamPosition position, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = RabbitMqSettings.From(configuration);
        var system = await StreamSystem.Create(new StreamSystemConfig
        {
            UserName = settings.Username,
            Password = settings.Password,
            VirtualHost = settings.VirtualHost,
            Endpoints = RabbitMqSettings.ParseNodes(settings.StreamNodes)
                .Select(n => (EndPoint)new DnsEndPoint(n.Host, n.Port))
                .ToList(),
            ClientProvidedName = $"tracking-{reference}",
        });

        var consumer = await Consumer.Create(new ConsumerConfig(system, OrderEventsTopology.SuperStream)
        {
            Reference = reference,
            IsSuperStream = true,
            IsSingleActiveConsumer = true,
            OffsetSpec = new OffsetTypeFirst(),
            // Bir partition'da aktif okuyucu olunca nereden başlanacağını broker sorar: offset DB'den gelir.
            ConsumerUpdateListener = async (_, stream, isActive) =>
            {
                var offset = await LoadOffsetAsync(stream);
                logger.LogInformation("{Reference} {Stream} aktif={IsActive}, başlangıç offset={Offset}",
                    reference, stream, isActive, offset?.ToString() ?? "first");
                return offset is null ? new OffsetTypeFirst() : new OffsetTypeOffset((ulong)offset.Value + 1);
            },
            MessageHandler = (stream, _, context, message) =>
                HandleAsync(new StreamPosition(stream, (long)context.Offset), message, stoppingToken),
        });

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }

        await consumer.Close();
        await system.Close();
    }

    private async Task HandleAsync(StreamPosition position, Message message, CancellationToken ct)
    {
        OrderEventEnvelope evt;
        try
        {
            evt = OrderEventEnvelope.Parse(message);
        }
        catch (Exception ex)
        {
            await ParkAsync(position, System.Text.Encoding.UTF8.GetString(message.Data.Contents.ToArray()), ex);
            return;
        }

        using var activity = Source.StartActivity($"{reference} {evt.EventType}", ActivityKind.Consumer, evt.Parent);
        activity?.SetTag("messaging.system", "rabbitmq-stream");
        activity?.SetTag("messaging.destination.name", position.Stream);
        activity?.SetTag("messaging.message.id", evt.MessageId);
        activity?.SetTag("shop.order_id", evt.OrderId);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await ProcessAsync(position, evt, ct);
                return;
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (attempt < RetryDelays.Length)
            {
                logger.LogWarning(ex, "{Reference} {Stream}@{Offset} deneme {Attempt} başarısız",
                    reference, position.Stream, position.Offset, attempt + 1);
                await Task.Delay(RetryDelays[attempt], ct);
            }
            catch (Exception ex)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                await ParkAsync(position, evt.Raw, ex);
                return;
            }
        }
    }

    private async Task ProcessAsync(StreamPosition position, OrderEventEnvelope evt, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();

        var duplicate = await db.Set<ProcessedMessage>()
            .AnyAsync(p => p.Reference == reference && p.MessageId == evt.MessageId, ct);
        if (duplicate)
        {
            logger.LogInformation("{Reference} {MessageId} tekrar geldi, atlandı", reference, evt.MessageId);
        }
        else
        {
            await ProjectAsync(db, evt, position, ct);
            db.Add(new ProcessedMessage { Reference = reference, MessageId = evt.MessageId, ProcessedAt = DateTime.UtcNow });
        }

        await SetOffsetAsync(db, position);
        await db.SaveChangesAsync(ct); // okuma modeli + tekrar kaydı + offset tek transaction

        logger.LogInformation("{Reference} {Stream}@{Offset} {EventType} {OrderId}",
            reference, position.Stream, position.Offset, evt.EventType, evt.OrderId);
    }

    private async Task ParkAsync(StreamPosition position, string body, Exception error)
    {
        logger.LogError(error, "{Reference} {Stream}@{Offset} parked_messages'a alındı", reference, position.Stream, position.Offset);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        db.Add(new ParkedMessage
        {
            Reference = reference,
            Stream = position.Stream,
            Offset = position.Offset,
            Error = error.Message,
            Body = body,
            ParkedAt = DateTime.UtcNow,
        });
        await SetOffsetAsync(db, position);
        await db.SaveChangesAsync();
    }

    private async Task SetOffsetAsync(TDbContext db, StreamPosition position)
    {
        var row = await db.Set<StreamOffset>().FindAsync(reference, position.Stream);
        if (row is null)
            db.Add(row = new StreamOffset { Reference = reference, Stream = position.Stream });
        row.Offset = position.Offset;
        row.UpdatedAt = DateTime.UtcNow;
    }

    private async Task<long?> LoadOffsetAsync(string stream)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var row = await db.Set<StreamOffset>().AsNoTracking()
            .FirstOrDefaultAsync(o => o.Reference == reference && o.Stream == stream);
        return row?.Offset;
    }
}
