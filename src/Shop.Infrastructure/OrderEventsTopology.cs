using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using Shop.Contracts;

namespace Shop.Infrastructure;

public static class OrderEventsTopology
{
    public const string SuperStream = "order-events";
    public const string OrderEventExchange = "Shop.Contracts:IOrderEvent"; 

    public static async Task EnsureAsync(IConfiguration configuration, CancellationToken ct = default)
    {
        var settings = RabbitMqSettings.From(configuration);
        var factory = new ConnectionFactory
        {
            UserName = settings.Username,
            Password = settings.Password,
            VirtualHost = settings.VirtualHost,
        };
        var endpoints = RabbitMqSettings.ParseNodes(settings.AmqpNodes)
            .Select(n => new AmqpTcpEndpoint(n.Host, n.Port))
            .ToList();

        await using var connection = await factory.CreateConnectionAsync(endpoints, "order-events-topology", ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
 
        await channel.ExchangeDeclareAsync(SuperStream, ExchangeType.Direct, durable: true, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-super-stream"] = true }, cancellationToken: ct);

        for (var i = 0; i < PartitionKey.Partitions; i++)
        {
            var partition = $"{SuperStream}-{i}";
            await channel.QueueDeclareAsync(partition, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-queue-type"] = "stream",
                    ["x-max-age"] = "7D",
                }, cancellationToken: ct);
            await channel.QueueBindAsync(partition, SuperStream, routingKey: i.ToString(),
                arguments: new Dictionary<string, object?> { ["x-stream-partition-order"] = i }, cancellationToken: ct);
        }

        await channel.ExchangeDeclareAsync(OrderEventExchange, ExchangeType.Fanout, durable: true, autoDelete: false,
            cancellationToken: ct);
        await channel.ExchangeBindAsync(destination: SuperStream, source: OrderEventExchange, routingKey: "",
            cancellationToken: ct);

        foreach (var exchange in OrderEventExchanges)
        {
            await channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true, autoDelete: false,
                cancellationToken: ct);
            await channel.ExchangeBindAsync(destination: OrderEventExchange, source: exchange, routingKey: "",
                cancellationToken: ct);
        }
    }

    public static IEnumerable<string> OrderEventExchanges =>
        typeof(IOrderEvent).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IOrderEvent).IsAssignableFrom(t))
            .Select(t => $"{t.Namespace}:{t.Name}");
}
