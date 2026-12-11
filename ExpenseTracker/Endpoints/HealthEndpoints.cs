using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace ExpenseTracker.Endpoints;

// Public, because hosting platforms call these without a token. They only answer "Healthy" or "Unhealthy".
public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        // Is the app running? It ignores the database on purpose: restarting the app does not fix a database that is down.
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

        // Can the app handle requests? Returns 503 when the database cannot be reached.
        app.MapHealthChecks("/health/ready");
    }
}
