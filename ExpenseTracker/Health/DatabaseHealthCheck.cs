using ExpenseTracker.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ExpenseTracker.Health;

public class DatabaseHealthCheck(IOptions<ConnectionStringOptions> options) : IHealthCheck
{
    private const int TimeoutSeconds = 3;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // Logs in on a new connection instead of running a query on one from the pool. When the database hangs,
        // cancelling a query also waits for the database, so the check would hang too instead of timing out.
        // The timeout is set here because the driver does not stop a login early when the cancellation token asks it to.
        var connectionString = new NpgsqlConnectionStringBuilder(options.Value.DefaultConnection)
        {
            Pooling = false,
            Timeout = TimeoutSeconds
        };
        await using var connection = new NpgsqlConnection(connectionString.ConnectionString);

        // If this throws, the app is reported as unhealthy and the reason goes to the log.
        await connection.OpenAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
