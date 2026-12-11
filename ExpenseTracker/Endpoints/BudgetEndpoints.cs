using System.Globalization;
using System.Security.Claims;
using ExpenseTracker.Data;
using ExpenseTracker.Dtos;
using ExpenseTracker.Extensions;
using ExpenseTracker.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Endpoints;

public static class BudgetEndpoints
{
    private const string MonthFormat = "yyyy-MM";

    private static readonly Dictionary<string, string[]> MonthErrors = new()
    {
        ["Month"] = ["The Month field must be a year and month, for example 2026-03."]
    };

    public static void MapBudgetEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/budgets").RequireAuthorization();

        group.MapGet("/", async (string? month, [AsParameters] PaginationQuery pagination, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            if (ParseMonthOrNull(month, timeProvider) is not { } monthStart)
                return Results.ValidationProblem(MonthErrors);

            var budgets = OwnBudgets(dbContext, user)
                .OrderBy(b => b.Category.Name)
                .ThenBy(b => b.BudgetId);

            return Results.Ok(await WithSpending(budgets, monthStart).ToPagedResponseAsync(pagination, cancellationToken));
        });

        group.MapGet("/{id:int}", async (int id, string? month, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            if (ParseMonthOrNull(month, timeProvider) is not { } monthStart)
                return Results.ValidationProblem(MonthErrors);

            var budget = await WithSpending(OwnBudgets(dbContext, user).Where(b => b.BudgetId == id), monthStart)
                .SingleOrDefaultAsync(cancellationToken);

            return budget is null ? Results.NotFound() : Results.Ok(budget);
        });

        group.MapPost("/", async (CreateBudgetDto budgetDto, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider) =>
        {
            int userId = GetUserId(user);
            bool categoryExists = await dbContext.Categories.AnyAsync(c => c.CategoryId == budgetDto.CategoryId && c.UserId == userId);
            if (!categoryExists)
                return Results.Problem(detail: $"Category '{budgetDto.CategoryId}' does not exist.", statusCode: StatusCodes.Status400BadRequest);

            // The unique index on CategoryId covers simultaneous requests that both pass this check.
            bool budgetExists = await dbContext.Budgets.AnyAsync(b => b.CategoryId == budgetDto.CategoryId);
            if (budgetExists)
                return Results.Problem(detail: "This category already has a budget.", statusCode: StatusCodes.Status409Conflict);

            var budget = new Budget { CategoryId = budgetDto.CategoryId, MonthlyLimit = budgetDto.MonthlyLimit };
            dbContext.Budgets.Add(budget);
            await dbContext.SaveChangesAsync();

            // The category may already have expenses this month, so the response includes them.
            var response = await WithSpending(dbContext.Budgets.Where(b => b.BudgetId == budget.BudgetId), CurrentMonth(timeProvider)).SingleAsync();
            return Results.Created($"/budgets/{budget.BudgetId}", response);
        });

        group.MapPatch("/{id:int}", async (int id, UpdateBudgetDto updateDto, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider) =>
        {
            var budget = await OwnBudgets(dbContext, user).FirstOrDefaultAsync(b => b.BudgetId == id);
            if (budget is null)
                return Results.NotFound();

            budget.MonthlyLimit = updateDto.MonthlyLimit;
            await dbContext.SaveChangesAsync();

            return Results.Ok(await WithSpending(dbContext.Budgets.Where(b => b.BudgetId == id), CurrentMonth(timeProvider)).SingleAsync());
        });

        group.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user, AppDbContext dbContext) =>
        {
            var budget = await OwnBudgets(dbContext, user).FirstOrDefaultAsync(b => b.BudgetId == id);
            if (budget is null)
                return Results.NotFound();

            dbContext.Budgets.Remove(budget);
            await dbContext.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static int GetUserId(ClaimsPrincipal user) => int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static IQueryable<Budget> OwnBudgets(AppDbContext dbContext, ClaimsPrincipal user)
    {
        int userId = GetUserId(user);
        return dbContext.Budgets.Where(b => b.Category.UserId == userId);
    }

    // Months start at midnight UTC on the 1st, like the whole UTC days in /expenses/summary.
    private static DateOnly CurrentMonth(TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow();
        return new DateOnly(now.Year, now.Month, 1);
    }

    // No month means the current one. Returns null when the value is not a valid month.
    private static DateOnly? ParseMonthOrNull(string? month, TimeProvider timeProvider)
    {
        if (month is null)
            return CurrentMonth(timeProvider);

        // The last supported month has no following month to use as the end of the range.
        return DateOnly.TryParseExact(month, MonthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart)
            && monthStart < new DateOnly(9999, 12, 1)
                ? monthStart
                : null;
    }

    // Spending is calculated from the expenses each time, so edited, deleted and backdated expenses are always counted correctly.
    private static IQueryable<BudgetResponseDto> WithSpending(IQueryable<Budget> budgets, DateOnly monthStart)
    {
        var from = monthStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var before = monthStart.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var month = monthStart.ToString(MonthFormat, CultureInfo.InvariantCulture);

        return budgets.Select(b => new BudgetResponseDto
        {
            BudgetId = b.BudgetId,
            CategoryId = b.CategoryId,
            CategoryName = b.Category.Name,
            Month = month,
            MonthlyLimit = b.MonthlyLimit,
            Spent = b.Category.Expenses
                .Where(e => e.ExpenseDate >= from && e.ExpenseDate < before)
                .Sum(e => e.Amount)
        });
    }
}
