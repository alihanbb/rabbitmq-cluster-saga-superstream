using Microsoft.EntityFrameworkCore;
using Shop.Infrastructure.Streams;

namespace Shop.Tracking;

public class TimelineEntry
{
    public long Id { get; set; }
    public Guid OrderId { get; set; }
    public string EventType { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public string Partition { get; set; } = "";
    public long Offset { get; set; }
}

public class AuditEntry
{
    public Guid MessageId { get; set; }
    public Guid OrderId { get; set; }
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
    public string Partition { get; set; } = "";
    public long Offset { get; set; }
    public DateTime RecordedAt { get; set; }
}

public class TrackingDbContext(DbContextOptions<TrackingDbContext> options) : DbContext(options)
{
    public DbSet<TimelineEntry> Timeline => Set<TimelineEntry>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TimelineEntry>(e =>
        {
            e.ToTable("order_timeline");
            e.HasIndex(x => x.OrderId);
        });
        modelBuilder.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.HasKey(x => x.MessageId);
            e.Property(x => x.Payload).HasColumnType("jsonb");
        });
        modelBuilder.AddStreamReaderTables();
    }
}
