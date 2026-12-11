using Microsoft.EntityFrameworkCore;
using Shop.Infrastructure;

namespace Shop.Order;

public class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<OrderState> Orders => Set<OrderState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderState>(e =>
        {
            e.ToTable("order_state");
            e.HasKey(x => x.CorrelationId);
            e.Property(x => x.CurrentState).HasMaxLength(64);
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        modelBuilder.AddMessagingTables();
    }
}
