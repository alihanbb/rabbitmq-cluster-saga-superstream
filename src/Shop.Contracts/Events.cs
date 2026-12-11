namespace Shop.Contracts;

public interface IOrderEvent
{
    Guid OrderId { get; }
}

public record OrderSubmitted(Guid OrderId, string ProductId, int Quantity, decimal Amount, string? TestScenario) : IOrderEvent;
public record StockReserved(Guid OrderId) : IOrderEvent;
public record StockReservationFailed(Guid OrderId, string Reason) : IOrderEvent;
public record PaymentSucceeded(Guid OrderId, string PaymentId) : IOrderEvent;
public record PaymentFailed(Guid OrderId, string Reason) : IOrderEvent;
public record PaymentRefunded(Guid OrderId, decimal Amount) : IOrderEvent;
public record InvoiceCreated(Guid OrderId, string InvoiceNo) : IOrderEvent;
public record ShipmentCreated(Guid OrderId, string TrackingNo) : IOrderEvent;
public record OrderCompleted(Guid OrderId) : IOrderEvent;
public record OrderCancelled(Guid OrderId, string Reason) : IOrderEvent;
