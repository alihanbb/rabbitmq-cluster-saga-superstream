using MassTransit;
using Shop.Contracts;

namespace Shop.Shipping;

public class ShippingConsumer : IConsumer<CreateShipment>
{
    public Task Consume(ConsumeContext<CreateShipment> context) =>
        context.Publish(new ShipmentCreated(context.Message.OrderId,
            $"TRK-{context.Message.OrderId.ToString("N")[..8].ToUpperInvariant()}"));
}
