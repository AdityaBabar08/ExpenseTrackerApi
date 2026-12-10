using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

public class CategoryCreateDto
{
    [Required]
    [StringLength(50)]
    public string CategoryName { get; set; } = string.Empty;
}
