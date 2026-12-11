using Microsoft.EntityFrameworkCore;
using Shop.Infrastructure;

namespace Shop.Stock;

public class StockItem
{
    public string ProductId { get; set; } = "";
    public int Available { get; set; }
}

public class Reservation
{
    public Guid OrderId { get; set; }            // unique: aynı sipariş için ikinci rezervasyon yapılamaz
    public string ProductId { get; set; } = "";
    public int Quantity { get; set; }
    public bool Released { get; set; }
}

public class StockDbContext(DbContextOptions<StockDbContext> options) : DbContext(options)
{
    public DbSet<StockItem> Stock => Set<StockItem>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StockItem>(e =>
        {
            e.ToTable("stock");
            e.HasKey(x => x.ProductId);
            e.HasData(new StockItem { ProductId = "p-1", Available = 1000 },
                      new StockItem { ProductId = "p-2", Available = 5 });
        });
        modelBuilder.Entity<Reservation>(e =>
        {
            e.ToTable("reservations");
            e.HasKey(x => x.OrderId);
        });
        modelBuilder.AddMessagingTables();
    }
}
