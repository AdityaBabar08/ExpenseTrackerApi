using ExpenseTracker.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ExpenseTracker.Data;

public static class DatabaseMigrator
{
    // Building an index on a large table can take much longer than a normal query.
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(10);

    // Any number works, as long as nothing else in this database uses the same one.
    private const long LockId = 7_203_114_905;

    // Applies the migrations that the database does not have yet. Returns the exit code for the process, so that a
    // deployment stops when it fails.
    public static async Task<int> MigrateAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseMigrator));

        try
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
            database.SetCommandTimeout(CommandTimeout);

            var creator = database.GetService<IRelationalDatabaseCreator>();
            if (!await creator.ExistsAsync())
                await creator.CreateAsync();

            // EF Core's own lock does not stop two runs from applying the same migration, so this one covers the whole run.
            // A second run waits here and then finds nothing left to do. The lock has its own connection outside the pool,
            // so Postgres releases it as soon as that connection closes, also when the process crashes.
            var connectionString = scope.ServiceProvider.GetRequiredService<IOptions<ConnectionStringOptions>>().Value.DefaultConnection;
            await using var lockConnection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
            await lockConnection.OpenAsync();
            await using var lockCommand = new NpgsqlCommand($"SELECT pg_advisory_lock({LockId})", lockConnection) { CommandTimeout = (int)CommandTimeout.TotalSeconds };
            await lockCommand.ExecuteNonQueryAsync();

            await database.MigrateAsync();
        }
        catch (Exception exception)
        {
            logger.LogCritical(exception, "Migrating the database failed");
            return 1;
        }

        logger.LogInformation("The database is up to date");
        return 0;
    }
}
