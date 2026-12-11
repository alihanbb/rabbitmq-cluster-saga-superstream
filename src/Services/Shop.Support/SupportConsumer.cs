using MassTransit;
using Shop.Contracts;

namespace Shop.Support;

public class SupportConsumer(ILogger<SupportConsumer> logger) : IConsumer<OpenSupportTicket>
{
    public Task Consume(ConsumeContext<OpenSupportTicket> context)
    {
        logger.LogWarning("Destek kaydı açıldı: sipariş {OrderId}, neden: {Reason}",
            context.Message.OrderId, context.Message.Reason);
        return Task.CompletedTask;
    }
}
