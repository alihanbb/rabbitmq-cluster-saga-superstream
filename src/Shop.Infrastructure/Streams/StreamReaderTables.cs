using Microsoft.EntityFrameworkCore;

namespace Shop.Infrastructure.Streams;

public class ProcessedMessage
{
    public string Reference { get; set; } = "";   // okuyucu grubu (timeline, audit)
    public Guid MessageId { get; set; }
    public DateTime ProcessedAt { get; set; }
}

public class StreamOffset
{
    public string Reference { get; set; } = "";
    public string Stream { get; set; } = "";      // partition (order-events-0 ...)
    public long Offset { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class ParkedMessage
{
    public long Id { get; set; }
    public string Reference { get; set; } = "";
    public string Stream { get; set; } = "";
    public long Offset { get; set; }
    public string Error { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime ParkedAt { get; set; }
}

public static class StreamReaderModel
{
    public static ModelBuilder AddStreamReaderTables(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProcessedMessage>(e =>
        {
            e.ToTable("processed_messages");
            e.HasKey(x => new { x.Reference, x.MessageId });
        });
        modelBuilder.Entity<StreamOffset>(e =>
        {
            e.ToTable("stream_offsets");
            e.HasKey(x => new { x.Reference, x.Stream });
        });
        modelBuilder.Entity<ParkedMessage>(e => e.ToTable("parked_messages"));
        return modelBuilder;
    }
}
