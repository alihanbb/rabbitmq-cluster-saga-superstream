using MassTransit;
using Shop.Contracts;

namespace Shop.Payment;

public class ProcessPaymentConsumer(ILogger<ProcessPaymentConsumer> logger) : IConsumer<ProcessPayment>
{
    public async Task Consume(ConsumeContext<ProcessPayment> context)
    {
        var m = context.Message;
        if (m.TestScenario == "PaymentTimeout")
        {
            logger.LogWarning("Ödeme {OrderId}: test senaryosu gereği cevap verilmiyor", m.OrderId);
            return;
        }

        if (m.Amount >= 10000)
            await context.Publish(new PaymentFailed(m.OrderId, $"Ödeme reddedildi: {m.Amount} limitin üzerinde"));
        else
            await context.Publish(new PaymentSucceeded(m.OrderId, $"PAY-{m.OrderId.ToString("N")[..8].ToUpperInvariant()}"));
    }
}

public class RefundPaymentConsumer(ILogger<RefundPaymentConsumer> logger) : IConsumer<RefundPayment>
{
    public async Task Consume(ConsumeContext<RefundPayment> context)
    {
        logger.LogWarning("Ödeme {OrderId}: {Amount} iade edildi", context.Message.OrderId, context.Message.Amount);
        await context.Publish(new PaymentRefunded(context.Message.OrderId, context.Message.Amount));
    }
}
