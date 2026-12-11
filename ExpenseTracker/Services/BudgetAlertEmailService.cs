using System.Globalization;
using ExpenseTracker.Data;
using ExpenseTracker.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Services;

// Emails the alerts saved by BudgetAlertService. The BudgetAlerts table is the queue (the outbox pattern), so an alert
// that was saved is not lost when the app or the mail server goes down.
// An email can be sent twice if the app stops between sending it and recording that. For a warning, that is better than never.
public class BudgetAlertEmailService(AppDbContext dbContext, IEmailSender emailSender, TimeProvider timeProvider, ILogger<BudgetAlertEmailService> logger)
{
    public const int MaxAttempts = 10;

    // Must stay shorter than the first retry delay, so that an alert is never retried while it is still being sent.
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);

    // Tries to email one alert that is due. Returns false when there are none.
    public async Task<bool> SendNextAsync(CancellationToken cancellationToken)
    {
        var alert = await ClaimNextAsync(cancellationToken);
        if (alert is null)
            return false;

        try
        {
            await SendAsync(alert.BudgetAlertId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Nothing to undo: claiming the alert already scheduled the next attempt.
            if (alert.NextEmailAttemptAt is null)
                logger.LogError(exception, "Giving up on the email for budget alert {BudgetAlertId} after {Attempts} attempts", alert.BudgetAlertId, alert.EmailAttempts);
            else
                logger.LogWarning(exception, "Attempt {Attempts} to email budget alert {BudgetAlertId} failed. Next attempt at {NextAttempt:O}", alert.EmailAttempts, alert.BudgetAlertId, alert.NextEmailAttemptAt);
        }

        return true;
    }

    // Schedules the next attempt before this one starts. If the app crashes while sending, the alert is simply due again later.
    private async Task<BudgetAlert?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // SKIP LOCKED lets several instances of the app share the work without claiming the same alert.
        var alert = (await dbContext.BudgetAlerts
            .FromSql($"""
                SELECT * FROM "BudgetAlerts"
                WHERE "NextEmailAttemptAt" <= {now}
                ORDER BY "NextEmailAttemptAt"
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken))
            .SingleOrDefault();

        if (alert is null)
            return null;

        alert.EmailAttempts++;
        alert.NextEmailAttemptAt = alert.EmailAttempts < MaxAttempts ? now + RetryDelay(alert.EmailAttempts) : null;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The lock is released here, so a slow mail server never blocks the database.
        return alert;
    }

    // 1, 2, 4, 8, 16 and 32 minutes, and then every hour.
    private static TimeSpan RetryDelay(int attempts)
    {
        var delay = TimeSpan.FromMinutes(Math.Pow(2, attempts - 1));
        return delay < MaxRetryDelay ? delay : MaxRetryDelay;
    }

    private async Task SendAsync(int alertId, CancellationToken cancellationToken)
    {
        var details = await dbContext.BudgetAlerts
            .Where(a => a.BudgetAlertId == alertId)
            .Select(a => new { a.Budget.Category.User.Email, CategoryName = a.Budget.Category.Name, a.Month, a.Threshold, a.MonthlyLimit, a.Spent })
            .SingleOrDefaultAsync(cancellationToken);

        // The budget was deleted after the alert was claimed.
        if (details is null)
            return;

        var month = details.Month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        var subject = $"You have used {details.Threshold}% of your {details.CategoryName} budget";
        var body = string.Create(CultureInfo.InvariantCulture,
            $"You have spent {details.Spent:N2} of your {details.MonthlyLimit:N2} {details.CategoryName} budget for {month}.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SendTimeout);
        await emailSender.SendAsync(details.Email, subject, body, timeout.Token);

        // Not cancellable: the email is out, so a shutdown at this moment should not cause a second one.
        var sentAt = timeProvider.GetUtcNow().UtcDateTime;
        await dbContext.BudgetAlerts
            .Where(a => a.BudgetAlertId == alertId)
            .ExecuteUpdateAsync(a => a
                .SetProperty(x => x.EmailSentAt, sentAt)
                .SetProperty(x => x.NextEmailAttemptAt, (DateTime?)null), CancellationToken.None);
    }
}
