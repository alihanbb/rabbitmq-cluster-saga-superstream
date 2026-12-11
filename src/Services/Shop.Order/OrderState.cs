using MassTransit;

namespace Shop.Order;

public class OrderState : SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }          // = OrderId
    public string CurrentState { get; set; } = "";
    public string ProductId { get; set; } = "";
    public int Quantity { get; set; }
    public decimal Amount { get; set; }
    public string? TestScenario { get; set; }
    public string? PaymentId { get; set; }
    public string? InvoiceNo { get; set; }
    public string? TrackingNo { get; set; }
    public string? Reason { get; set; }
    public List<string> History { get; set; } = [];
    public Guid? PaymentTimeoutTokenId { get; set; }
    public Guid? FulfillmentTimeoutTokenId { get; set; }
    public uint RowVersion { get; set; }             // PostgreSQL xmin: optimistic concurrency
}
public sealed record PaymentTimeoutExpired(Guid OrderId);
public sealed record FulfillmentTimeoutExpired(Guid OrderId);
