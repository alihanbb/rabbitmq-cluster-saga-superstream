namespace Shop.Contracts;

public record ReserveStock(Guid OrderId, string ProductId, int Quantity);
public record ReleaseStock(Guid OrderId);
public record ProcessPayment(Guid OrderId, decimal Amount, string? TestScenario);
public record RefundPayment(Guid OrderId, decimal Amount);
public record CreateInvoice(Guid OrderId, decimal Amount, string? TestScenario);
public record CreateShipment(Guid OrderId, string ProductId, int Quantity);
public record OpenSupportTicket(Guid OrderId, string Reason);
