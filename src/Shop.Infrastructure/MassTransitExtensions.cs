using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shop.Contracts;

namespace Shop.Infrastructure;

public static class MassTransitExtensions
{
    public static IHostApplicationBuilder AddShopMassTransit<TDbContext>(
        this IHostApplicationBuilder builder,
        string database,
        Action<IBusRegistrationConfigurator>? configure = null,
        Action<IBusRegistrationContext, IRabbitMqBusFactoryConfigurator>? configureBus = null)
        where TDbContext : DbContext
    {
        builder.AddShopDbContext<TDbContext>(database);
        CommandRoutes.Register();
        var rabbit = RabbitMqSettings.From(builder.Configuration);

        builder.Services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();

            x.AddEntityFrameworkOutbox<TDbContext>(o =>
            {
                o.UsePostgres();
                o.IsolationLevel = System.Data.IsolationLevel.ReadCommitted;
                o.UseBusOutbox(); 
                o.QueryDelay = TimeSpan.FromSeconds(1);
            });

            // Her receive endpoint: retry -> inbox/outbox -> quorum queue
            x.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseMessageRetry(r => r.Intervals(1000, 5000, 30000));
                endpoint.UseEntityFrameworkOutbox<TDbContext>(context);
                if (endpoint is IRabbitMqReceiveEndpointConfigurator rmq)
                {
                    rmq.SetQuorumQueue();
                    rmq.PrefetchCount = 10;
                }
            });

            configure?.Invoke(x);

            x.UsingRabbitMq((context, cfg) =>
            {
                var nodes = RabbitMqSettings.ParseNodes(rabbit.AmqpNodes);
                cfg.Host(nodes[0].Host, (ushort)nodes[0].Port, rabbit.VirtualHost, h =>
                {
                    h.Username(rabbit.Username);
                    h.Password(rabbit.Password);
                    h.UseCluster(c =>
                    {
                        foreach (var (host, port) in nodes)
                            c.Node($"{host}:{port}");
                    });
                });

                // IOrderEvent yayınlarına partition numarasını routing key olarak yazar.
                cfg.UsePublishFilter(typeof(PartitionKeyFilter<>), context);

                configureBus?.Invoke(context, cfg);
                cfg.ConfigureEndpoints(context);
            });
        });

        return builder;
    }
}

public static class CommandRoutes
{
    private static readonly Lazy<bool> Registered = new(() =>
    {
        EndpointConvention.Map<ReserveStock>(new Uri("queue:stock-commands"));
        EndpointConvention.Map<ReleaseStock>(new Uri("queue:stock-commands"));
        EndpointConvention.Map<ProcessPayment>(new Uri("queue:payment-commands"));
        EndpointConvention.Map<RefundPayment>(new Uri("queue:payment-commands"));
        EndpointConvention.Map<CreateInvoice>(new Uri("queue:invoice-commands"));
        EndpointConvention.Map<CreateShipment>(new Uri("queue:shipping-commands"));
        EndpointConvention.Map<OpenSupportTicket>(new Uri("queue:support-commands"));
        return true;
    });

    public static void Register() => _ = Registered.Value;
}

public sealed class PartitionKeyFilter<T> : IFilter<PublishContext<T>> where T : class
{
    public Task Send(PublishContext<T> context, IPipe<PublishContext<T>> next)
    {
        if (context.Message is IOrderEvent orderEvent)
            context.SetRoutingKey(PartitionKey.For(orderEvent.OrderId));
        return next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("partitionKey");
}
