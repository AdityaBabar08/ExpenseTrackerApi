namespace ExpenseTracker.Models;

// A spending limit for one category. The same limit applies to every month.
// The owner is the category's owner, so there is no separate UserId that could disagree with it.
public class Budget
{
    public int BudgetId { get; set; }
    public decimal MonthlyLimit { get; set; }
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
}
