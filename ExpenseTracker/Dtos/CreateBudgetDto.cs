using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

public class CreateBudgetDto
{
    [Range(1, int.MaxValue, ErrorMessage = "The CategoryId field is required.")]
    public int CategoryId { get; set; }

    // The upper limit is the largest value that fits the numeric(18,2) column.
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal MonthlyLimit { get; set; }
}
