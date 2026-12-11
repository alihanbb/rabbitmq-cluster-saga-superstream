using MassTransit;
using Shop.Contracts;

namespace Shop.Order;

public class OrderStateMachine : MassTransitStateMachine<OrderState>
{
    public State StockPending { get; private set; } = null!;
    public State PaymentPending { get; private set; } = null!;
    public State Fulfilling { get; private set; } = null!;
    public State Completed { get; private set; } = null!;
    public State Cancelled { get; private set; } = null!;

    public Event<OrderSubmitted> Submitted { get; private set; } = null!;
    public Event<StockReserved> StockReserved { get; private set; } = null!;
    public Event<StockReservationFailed> StockReservationFailed { get; private set; } = null!;
    public Event<PaymentSucceeded> PaymentSucceeded { get; private set; } = null!;
    public Event<PaymentFailed> PaymentFailed { get; private set; } = null!;
    public Event<InvoiceCreated> InvoiceCreated { get; private set; } = null!;
    public Event<ShipmentCreated> ShipmentCreated { get; private set; } = null!;

    public Schedule<OrderState, PaymentTimeoutExpired> PaymentTimeout { get; private set; } = null!;
    public Schedule<OrderState, FulfillmentTimeoutExpired> FulfillmentTimeout { get; private set; } = null!;

    public OrderStateMachine()
    {
        InstanceState(x => x.CurrentState);

        Event(() => Submitted, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => StockReserved, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => StockReservationFailed, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => PaymentSucceeded, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => PaymentFailed, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => InvoiceCreated, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => ShipmentCreated, e => e.CorrelateById(c => c.Message.OrderId));

        Schedule(() => PaymentTimeout, x => x.PaymentTimeoutTokenId, s =>
        {
            s.Delay = TimeSpan.FromSeconds(30);
            s.Received = r => r.CorrelateById(c => c.Message.OrderId);
        });
        Schedule(() => FulfillmentTimeout, x => x.FulfillmentTimeoutTokenId, s =>
        {
            s.Delay = TimeSpan.FromMinutes(2);
            s.Received = r => r.CorrelateById(c => c.Message.OrderId);
        });

        Initially(
            When(Submitted)
                .Then(c =>
                {
                    c.Saga.ProductId = c.Message.ProductId;
                    c.Saga.Quantity = c.Message.Quantity;
                    c.Saga.Amount = c.Message.Amount;
                    c.Saga.TestScenario = c.Message.TestScenario;
                })
                .Send(c => new ReserveStock(c.Saga.CorrelationId, c.Saga.ProductId, c.Saga.Quantity))
                .TransitionTo(StockPending));

        During(StockPending,
            When(StockReserved)
                .Send(c => new ProcessPayment(c.Saga.CorrelationId, c.Saga.Amount, c.Saga.TestScenario))
                .Schedule(PaymentTimeout, c => new PaymentTimeoutExpired(c.Saga.CorrelationId))
                .TransitionTo(PaymentPending),
            When(StockReservationFailed)
                .Then(c => c.Saga.Reason = c.Message.Reason)
                .TransitionTo(Cancelled)
                .Publish(c => new OrderCancelled(c.Saga.CorrelationId, c.Saga.Reason!)));

        During(PaymentPending,
            When(PaymentSucceeded)
                .Unschedule(PaymentTimeout)
                .Then(c => c.Saga.PaymentId = c.Message.PaymentId)
                .Send(c => new CreateInvoice(c.Saga.CorrelationId, c.Saga.Amount, c.Saga.TestScenario))
                .Send(c => new CreateShipment(c.Saga.CorrelationId, c.Saga.ProductId, c.Saga.Quantity))
                .Schedule(FulfillmentTimeout, c => new FulfillmentTimeoutExpired(c.Saga.CorrelationId))
                .TransitionTo(Fulfilling),
            When(PaymentFailed)
                .Unschedule(PaymentTimeout)
                .Then(c => c.Saga.Reason = c.Message.Reason)
                .Send(c => new ReleaseStock(c.Saga.CorrelationId))
                .Send(c => new OpenSupportTicket(c.Saga.CorrelationId, c.Saga.Reason!))
                .TransitionTo(Cancelled)
                .Publish(c => new OrderCancelled(c.Saga.CorrelationId, c.Saga.Reason!)),
            When(PaymentTimeout.Received)
                .Then(c => c.Saga.Reason = "Ödeme 30 saniye içinde yanıt vermedi")
                .Send(c => new ReleaseStock(c.Saga.CorrelationId))
                .Send(c => new OpenSupportTicket(c.Saga.CorrelationId, c.Saga.Reason!))
                .TransitionTo(Cancelled)
                .Publish(c => new OrderCancelled(c.Saga.CorrelationId, c.Saga.Reason!)));

        // Fatura ve kargo paralel çalışır; ikisi hangi sırayla gelirse gelsin ikisi de gelince tamamlanır.
        During(Fulfilling,
            When(InvoiceCreated)
                .Then(c => c.Saga.InvoiceNo = c.Message.InvoiceNo)
                .If(c => c.Saga.TrackingNo is not null, done => done
                    .Unschedule(FulfillmentTimeout)
                    .TransitionTo(Completed)
                    .Publish(c => new OrderCompleted(c.Saga.CorrelationId))),
            When(ShipmentCreated)
                .Then(c => c.Saga.TrackingNo = c.Message.TrackingNo)
                .If(c => c.Saga.InvoiceNo is not null, done => done
                    .Unschedule(FulfillmentTimeout)
                    .TransitionTo(Completed)
                    .Publish(c => new OrderCompleted(c.Saga.CorrelationId))),
            When(FulfillmentTimeout.Received)
                .Then(c => c.Saga.Reason = "Fatura veya kargo 2 dakika içinde tamamlanmadı; ödeme iade edildi")
                .Send(c => new RefundPayment(c.Saga.CorrelationId, c.Saga.Amount))
                .Send(c => new ReleaseStock(c.Saga.CorrelationId))
                .Send(c => new OpenSupportTicket(c.Saga.CorrelationId, c.Saga.Reason!))
                .TransitionTo(Cancelled)
                .Publish(c => new OrderCancelled(c.Saga.CorrelationId, c.Saga.Reason!)));

        During(Cancelled,
            When(PaymentSucceeded)
                .Then(c => c.Saga.History.Add($"{DateTime.UtcNow:HH:mm:ss.fff} geç gelen ödeme iade edildi"))
                .Send(c => new RefundPayment(c.Saga.CorrelationId, c.Saga.Amount)));

        WhenEnterAny(x => x.If(c => c.Saga.CurrentState != Initial.Name,
            h => h.Then(c => c.Saga.History.Add($"{DateTime.UtcNow:HH:mm:ss.fff} {c.Saga.CurrentState}"))));

        OnUnhandledEvent(x => x.Ignore());
    }
}
