namespace ExpenseTracker.Models;

// Records that a budget reached a threshold in one month. The limit and the amount spent are kept as they were at that moment.
public class BudgetAlert
{
    public int BudgetAlertId { get; set; }
    public int BudgetId { get; set; }
    public Budget Budget { get; set; } = null!;

    // The first day of the month.
    public DateOnly Month { get; set; }

    // Percent of the limit, for example 80.
    public int Threshold { get; set; }
    public decimal MonthlyLimit { get; set; }
    public decimal Spent { get; set; }
    public DateTime CreatedAt { get; set; }

    public DateTime? EmailSentAt { get; set; }
    public int EmailAttempts { get; set; }

    // Null when the email was sent, or when every attempt failed.
    public DateTime? NextEmailAttemptAt { get; set; }
}
