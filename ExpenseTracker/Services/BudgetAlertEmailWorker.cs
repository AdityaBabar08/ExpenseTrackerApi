namespace ExpenseTracker.Services;

// Checks for alerts to email every few seconds for as long as the app runs.
public class BudgetAlertEmailWorker(IServiceScopeFactory scopeFactory, ILogger<BudgetAlertEmailWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            do
            {
                try
                {
                    while (await SendNextAsync(stoppingToken)) { }
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // For example, the database is unavailable. An exception that escapes here would stop the whole app.
                    logger.LogError(exception, "Checking for budget alert emails failed. Trying again in {PollInterval}", PollInterval);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down.
        }
    }

    // Every alert gets its own scope, and so its own DbContext.
    private async Task<bool> SendNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BudgetAlertEmailService>().SendNextAsync(stoppingToken);
    }
}
