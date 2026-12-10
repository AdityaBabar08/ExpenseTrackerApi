using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

public class CreateExpenseDto
{
    [Required]
    [StringLength(100)]
    public string Title { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    // The upper limit is the largest value that fits the numeric(18,2) column.
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal Amount { get; set; }

    public DateTime ExpenseDate { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "The CategoryId field is required.")]
    public int CategoryId { get; set; }
}
