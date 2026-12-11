using MassTransit;
using Microsoft.EntityFrameworkCore;
using Shop.Contracts;

namespace Shop.Stock;

public class ReserveStockConsumer(StockDbContext db) : IConsumer<ReserveStock>
{
    public async Task Consume(ConsumeContext<ReserveStock> context)
    {
        var m = context.Message;

        if (await db.Reservations.AnyAsync(r => r.OrderId == m.OrderId))
        {
            await context.Publish(new StockReserved(m.OrderId)); // tekrar gelen komut: aynı cevap
            return;
        }

        var updated = await db.Stock
            .Where(s => s.ProductId == m.ProductId && s.Available >= m.Quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Available, x => x.Available - m.Quantity));

        if (updated == 0)
        {
            var item = await db.Stock.AsNoTracking().FirstOrDefaultAsync(s => s.ProductId == m.ProductId);
            var reason = item is null ? $"Ürün bulunamadı: {m.ProductId}" : $"Yetersiz stok: {item.Available} adet var";
            await context.Publish(new StockReservationFailed(m.OrderId, reason));
            return;
        }

        db.Reservations.Add(new Reservation { OrderId = m.OrderId, ProductId = m.ProductId, Quantity = m.Quantity });
        await context.Publish(new StockReserved(m.OrderId));
    }
}

public class ReleaseStockConsumer(StockDbContext db) : IConsumer<ReleaseStock>
{
    public async Task Consume(ConsumeContext<ReleaseStock> context)
    {
        var reservation = await db.Reservations.FindAsync(context.Message.OrderId);
        if (reservation is null || reservation.Released)
            return;

        await db.Stock
            .Where(s => s.ProductId == reservation.ProductId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Available, x => x.Available + reservation.Quantity));
        reservation.Released = true;
    }
}
