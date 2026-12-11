using ExpenseTracker.Data;
using ExpenseTracker.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Services;

public class BudgetAlertService(AppDbContext dbContext, TimeProvider timeProvider)
{
    // Percent of the limit, highest first.
    private static readonly int[] Thresholds = [100, 80];

    // Saves a new or changed expense together with any alert it causes, so one is never saved without the other.
    public async Task SaveExpenseAsync(Expense expense)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync();

        await dbContext.SaveChangesAsync();
        await AddAlertIfThresholdReachedAsync(expense);

        await transaction.CommitAsync();
    }

    private async Task AddAlertIfThresholdReachedAsync(Expense expense)
    {
        // An alert is only useful while the user can still act on it, so other months are ignored.
        var month = BudgetMonth.Current(timeProvider);
        var (from, before) = BudgetMonth.ToUtcRange(month);
        if (expense.ExpenseDate < from || expense.ExpenseDate >= before)
            return;

        // Transactions cannot see each other's unsaved expenses. Without this lock, two expenses that only pass
        // a threshold together would each see a total below it, and no alert would be created.
        // The lock makes the second one wait for the first to commit, and then its total includes both.
        var budget = (await dbContext.Budgets
            .FromSql($"""SELECT * FROM "Budgets" WHERE "CategoryId" = {expense.CategoryId} FOR UPDATE""")
            .AsNoTracking()
            .ToListAsync())
            .SingleOrDefault();

        if (budget is null)
            return;

        // This must stay a separate query after the lock, so that it sees what was committed during the wait.
        var spent = await dbContext.Expenses
            .Where(e => e.CategoryId == expense.CategoryId && e.ExpenseDate >= from && e.ExpenseDate < before)
            .SumAsync(e => e.Amount);

        // Only the highest threshold counts, so going straight from 0% to 120% gives one alert and not two.
        var reached = Thresholds.FirstOrDefault(threshold => spent * 100 >= budget.MonthlyLimit * threshold);
        if (reached == 0)
            return;

        // A higher alert also blocks the lower ones, so deleting an expense never leads to an 80% alert after a 100% alert.
        // Only alerts for the same limit count, so a user who changes the limit is warned about the new one.
        var alreadyAlerted = await dbContext.BudgetAlerts
            .AnyAsync(a => a.BudgetId == budget.BudgetId
                && a.Month == month
                && a.MonthlyLimit == budget.MonthlyLimit
                && a.Threshold >= reached);
        if (alreadyAlerted)
            return;

        var now = timeProvider.GetUtcNow().UtcDateTime;
        dbContext.BudgetAlerts.Add(new BudgetAlert
        {
            BudgetId = budget.BudgetId,
            Month = month,
            Threshold = reached,
            MonthlyLimit = budget.MonthlyLimit,
            Spent = spent,
            CreatedAt = now,

            // Due immediately. BudgetAlertEmailService sends it.
            NextEmailAttemptAt = now
        });
        await dbContext.SaveChangesAsync();
    }
}
