using Microsoft.EntityFrameworkCore;

namespace Shop.Order;

public static class QuartzSchema
{
    private const long LockKey = 0x5155_4152_545A; // "QUARTZ"

    public static async Task EnsureAsync(IHost app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("select pg_advisory_xact_lock({0})", LockKey);

        var exists = await db.Database
            .SqlQueryRaw<bool>("select exists (select 1 from information_schema.tables where table_name = 'qrtz_locks') as \"Value\"")
            .SingleAsync();
        if (!exists)
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "quartz_postgres.sql"));
            await db.Database.ExecuteSqlRawAsync(sql);
        }

        await tx.CommitAsync();
    }
}
