using MassTransit;
using Shop.Contracts;

namespace Shop.Invoice;

// testScenario=InvoicePoison: her denemede hata -> 3 retry -> invoice-commands_error kuyruğu.
public class InvoiceConsumer : IConsumer<CreateInvoice>
{
    public async Task Consume(ConsumeContext<CreateInvoice> context)
    {
        var m = context.Message;
        if (m.TestScenario == "InvoicePoison")
            throw new InvalidOperationException($"Fatura {m.OrderId}: zehirli mesaj (test senaryosu)");

        await context.Publish(new InvoiceCreated(m.OrderId, $"INV-{m.OrderId.ToString("N")[..8].ToUpperInvariant()}"));
    }
}
