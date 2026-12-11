using System.Security.Claims;
using ExpenseTracker.Data;
using ExpenseTracker.Dtos;
using ExpenseTracker.DTOs;
using ExpenseTracker.Extensions;
using ExpenseTracker.Models;
using ExpenseTracker.Services;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Endpoints;

public static class ExpenseEndpoints
{
    private static readonly Dictionary<string, string[]> ExpenseDateErrors = new()
    {
        ["ExpenseDate"] = ["The ExpenseDate field must include a timezone, for example 2026-03-20T10:00:00Z or 2026-03-20T10:00:00+05:30."]
    };

    // A date with no Z or offset is ambiguous, so it returns null instead of guessing a timezone.
    private static DateTime? ToUtcOrNull(DateTime date) =>
        date.Kind == DateTimeKind.Unspecified ? null : date.ToUniversalTime();

    public static void MapExpenseEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/expenses").RequireAuthorization();

        group.MapGet("/", async (string? category, [AsParameters] PaginationQuery pagination, ClaimsPrincipal user, AppDbContext dbContext, CancellationToken cancellationToken) =>
        {
            var claim = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (claim is null)
                return Results.Unauthorized();

            int userId = int.Parse(claim);
            var query = dbContext.Expenses.Where(e => e.UserId == userId);

            if (category is not null)
            {
                query = query.Where(e => e.Category.Name == category);
            }

            // Newest first. The ID keeps the order stable when dates are equal.
            var expenses = await query
                .OrderByDescending(e => e.ExpenseDate)
                .ThenByDescending(e => e.ExpenseId)
                .Select(e => new ExpenseResponseDto
                {
                    ExpenseId = e.ExpenseId,
                    Title = e.Title,
                    Description = e.Description,
                    Amount = e.Amount,
                    ExpenseDate = e.ExpenseDate,
                    CreatedAt = e.CreatedAt,
                    CategoryName = e.Category.Name
                })
                .ToPagedResponseAsync(pagination, cancellationToken);
            return Results.Ok(expenses);
        });

        group.MapGet("/{id:int}", async (int id, ClaimsPrincipal user, AppDbContext dbContext) =>
        {
            var claim = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (claim is null)
                return Results.Unauthorized();

            int userId = int.Parse(claim);
            var expense = await dbContext.Expenses
                                .Where(e => e.UserId == userId && e.ExpenseId == id)
                                .Select(e => new ExpenseResponseDto
                                {
                                    ExpenseId = e.ExpenseId,
                                    Title = e.Title,
                                    Description = e.Description,
                                    Amount = e.Amount,
                                    ExpenseDate = e.ExpenseDate,
                                    CreatedAt = e.CreatedAt,
                                    CategoryName = e.Category.Name
                                })
                                .FirstOrDefaultAsync();

            if (expense is null)
                return Results.NotFound();

            return Results.Ok(expense);

        });

        group.MapPost("/", async (CreateExpenseDto expenseDto, ClaimsPrincipal user, AppDbContext dbContext, BudgetAlertService budgetAlerts) =>
        {
            var claim = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (claim is null)
                return Results.Unauthorized();

            if (ToUtcOrNull(expenseDto.ExpenseDate) is not { } expenseDate)
                return Results.ValidationProblem(ExpenseDateErrors);

            int userId = int.Parse(claim);

            var category = await dbContext.Categories.FirstOrDefaultAsync(c => c.CategoryId == expenseDto.CategoryId && c.UserId == userId);
            if (category is null)
                return Results.Problem(detail: $"Category '{expenseDto.CategoryId}' does not exist.", statusCode: StatusCodes.Status400BadRequest);

            var expense = new Expense
            {
                Title = expenseDto.Title,
                Description = expenseDto.Description,
                Amount = expenseDto.Amount,
                ExpenseDate = expenseDate,
                UserId = userId,
                CategoryId = category.CategoryId
            };

            dbContext.Expenses.Add(expense);
            await budgetAlerts.SaveExpenseAsync(expense);
            return Results.Created($"/expenses/{expense.ExpenseId}", new ExpenseResponseDto
            {
                ExpenseId = expense.ExpenseId,
                Title = expense.Title,
                Description = expense.Description,
                Amount = expense.Amount,
                ExpenseDate = expense.ExpenseDate,
                CreatedAt = expense.CreatedAt,
                CategoryName = category.Name
            });
        });

        group.MapPatch("/{id:int}", async (int id, UpdateExpenseDto updateDto, ClaimsPrincipal user, AppDbContext dbContext, BudgetAlertService budgetAlerts) =>
        {
            var claim = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (claim is null)
                return Results.Unauthorized();

            int userId = int.Parse(claim);
            var expense = await dbContext.Expenses
                .Include(e => e.Category)
                .FirstOrDefaultAsync(e => e.ExpenseId == id && e.UserId == userId);

            if (expense is null)
                return Results.NotFound();

            if (updateDto.CategoryId.HasValue)
            {
                var category = await dbContext.Categories
                    .FirstOrDefaultAsync(c => c.CategoryId == updateDto.CategoryId.Value && c.UserId == userId);

                if (category is null)
                    return Results.Problem(detail: $"Category '{updateDto.CategoryId}' does not exist.", statusCode: StatusCodes.Status400BadRequest);

                expense.CategoryId = category.CategoryId;
                expense.Category = category;
            }

            if (updateDto.Title is not null) expense.Title = updateDto.Title;
            if (updateDto.Description is not null) expense.Description = updateDto.Description;
            if (updateDto.Amount.HasValue) expense.Amount = updateDto.Amount.Value;
            if (updateDto.ExpenseDate.HasValue)
            {
                if (ToUtcOrNull(updateDto.ExpenseDate.Value) is not { } expenseDate)
                    return Results.ValidationProblem(ExpenseDateErrors);

                expense.ExpenseDate = expenseDate;
            }

            await budgetAlerts.SaveExpenseAsync(expense);

            return Results.Ok(new ExpenseResponseDto
            {
                ExpenseId = expense.ExpenseId,
                Title = expense.Title,
                Description = expense.Description,
                Amount = expense.Amount,
                ExpenseDate = expense.ExpenseDate,
                CreatedAt = expense.CreatedAt,
                CategoryName = expense.Category.Name
            });
        });

        group.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user, AppDbContext dbContext) =>
        {
            var claim = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (claim is null)
                return Results.Unauthorized();

            int userId = int.Parse(claim);
            var expense = await dbContext.Expenses
                .FirstOrDefaultAsync(e => e.ExpenseId == id && e.UserId == userId);

            if (expense is null)
                return Results.NotFound();

            dbContext.Expenses.Remove(expense);
            await dbContext.SaveChangesAsync();

            return Results.NoContent();
        });

        group.MapGet("/summary", async (string? category, DateOnly? startdate, DateOnly? enddate, ClaimsPrincipal user, AppDbContext dbContext) =>
        {
            var claim = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (claim is null)
                return Results.Unauthorized();

            if (startdate > enddate)
                return Results.Problem(detail: "startdate must not be after enddate.", statusCode: StatusCodes.Status400BadRequest);

            int userId = int.Parse(claim);
            var query = dbContext.Expenses.Where(e => e.UserId == userId);

            if (category is not null)
            {
                var categoryName = category.ToLower();
                var categoryExists = await dbContext.Categories
                    .AnyAsync(c => c.UserId == userId && c.Name.ToLower() == categoryName);

                if (!categoryExists)
                    return Results.Problem(detail: $"Category '{category}' does not exist.", statusCode: StatusCodes.Status404NotFound);

                query = query.Where(e => e.Category.Name.ToLower() == categoryName);
            }

            // Dates are whole UTC days, and enddate is inclusive.
            if (startdate is { } start)
            {
                var from = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                query = query.Where(e => e.ExpenseDate >= from);
            }

            if (enddate is { } end)
            {
                var before = end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                query = query.Where(e => e.ExpenseDate < before);
            }

            // A single query keeps the total and count consistent. No matching rows gives null.
            var stats = await query
                .GroupBy(_ => 1)
                .Select(g => new { Total = g.Sum(e => e.Amount), Count = g.Count() })
                .FirstOrDefaultAsync();

            return Results.Ok(new ExpenseSummaryDto
            {
                TotalAmount = stats?.Total ?? 0,
                ExpenseCount = stats?.Count ?? 0,
                Category = category,
                StartDate = startdate,
                EndDate = enddate
            });
        });
    }
}
