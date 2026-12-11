using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseTracker.Dtos;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ExpenseTracker.Tests;

// The clock is stopped in the middle of March 2026, because alerts only apply to the current month.
[Collection(ApiCollection.Name)]
public class BudgetAlertTests(ApiFactory factory) : IDisposable
{
    private const string InMarch = "2026-03-10T12:00:00Z";
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly WebApplicationFactory<Program> _marchFactory = factory.WithFixedTime(Now);

    public void Dispose() => _marchFactory.Dispose();

    private async Task<HttpClient> CreateMarchClientAsync() =>
        _marchFactory.CreateClientFor(await factory.CreateLoggedInClientAsync());

    private static async Task<int> CreateBudgetAsync(HttpClient client, int categoryId, decimal monthlyLimit = 100m)
    {
        var response = await client.PostAsJsonAsync("/budgets", new { categoryId, monthlyLimit });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("budgetId").GetInt32();
    }

    // Oldest first, so that tests read in the order things happened.
    private static async Task<BudgetAlertResponseDto[]> GetAlertsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<PagedResponseDto<BudgetAlertResponseDto>>("/budgets/alerts"))!.Items.Reverse().ToArray();

    private static async Task AssertThresholdsAsync(HttpClient client, params int[] expected)
    {
        var alerts = await GetAlertsAsync(client);
        Assert.Equal(expected, alerts.Select(a => a.Threshold));
    }

    [Fact]
    public async Task CreateExpense_ReachesThresholds_AlertsOnceForEach()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);

        await client.CreateExpenseAsync(categoryId, amount: 79.99m, expenseDate: InMarch);
        await AssertThresholdsAsync(client);

        await client.CreateExpenseAsync(categoryId, amount: 0.01m, expenseDate: InMarch);
        await AssertThresholdsAsync(client, 80);

        await client.CreateExpenseAsync(categoryId, amount: 19.99m, expenseDate: InMarch);
        await AssertThresholdsAsync(client, 80);

        await client.CreateExpenseAsync(categoryId, amount: 0.01m, expenseDate: InMarch);
        await client.CreateExpenseAsync(categoryId, amount: 50m, expenseDate: InMarch);
        await AssertThresholdsAsync(client, 80, 100);
    }

    [Fact]
    public async Task Alert_KeepsLimitAndSpentFromWhenItHappened()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync("Food");
        var budgetId = await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        await client.CreateExpenseAsync(categoryId, amount: 85m, expenseDate: InMarch);

        await client.PatchAsJsonAsync($"/budgets/{budgetId}", new { monthlyLimit = 500 });
        await client.CreateExpenseAsync(categoryId, amount: 5m, expenseDate: InMarch);

        var alert = Assert.Single(await GetAlertsAsync(client));
        Assert.Equal(budgetId, alert.BudgetId);
        Assert.Equal("Food", alert.CategoryName);
        Assert.Equal("2026-03", alert.Month);
        Assert.Equal(80, alert.Threshold);
        Assert.Equal(100m, alert.MonthlyLimit);
        Assert.Equal(85m, alert.Spent);
        Assert.Equal(Now.UtcDateTime, alert.CreatedAt);
    }

    [Fact]
    public async Task CreateExpense_PassesBothThresholdsAtOnce_OnlyAlertsForTheHighest()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);

        var expense = await client.CreateExpenseAsync(categoryId, amount: 120m, expenseDate: InMarch);
        await AssertThresholdsAsync(client, 100);

        // Dropping back to between 80% and 100% must not give a late 80% alert.
        await client.DeleteAsync($"/expenses/{expense.ExpenseId}");
        await client.CreateExpenseAsync(categoryId, amount: 85m, expenseDate: InMarch);
        await AssertThresholdsAsync(client, 100);
    }

    [Fact]
    public async Task CreateExpense_ThresholdReachedAgainAfterDelete_DoesNotAlertAgain()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        var expense = await client.CreateExpenseAsync(categoryId, amount: 80m, expenseDate: InMarch);

        await client.DeleteAsync($"/expenses/{expense.ExpenseId}");
        await client.CreateExpenseAsync(categoryId, amount: 80m, expenseDate: InMarch);

        await AssertThresholdsAsync(client, 80);
    }

    [Fact]
    public async Task LimitChanged_AlertsAgainForTheNewLimitOnly()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var budgetId = await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        await client.CreateExpenseAsync(categoryId, amount: 100m, expenseDate: InMarch);

        await client.PatchAsJsonAsync($"/budgets/{budgetId}", new { monthlyLimit = 500 });
        await client.CreateExpenseAsync(categoryId, amount: 299m, expenseDate: InMarch);
        await AssertThresholdsAsync(client, 100);

        await client.CreateExpenseAsync(categoryId, amount: 1m, expenseDate: InMarch);
        await client.CreateExpenseAsync(categoryId, amount: 100m, expenseDate: InMarch);
        await client.CreateExpenseAsync(categoryId, amount: 1m, expenseDate: InMarch);
        var expected = new[] { (100m, 100), (500m, 80), (500m, 100) };
        Assert.Equal(expected, (await GetAlertsAsync(client)).Select(a => (a.MonthlyLimit, a.Threshold)));

        // Going back to a limit that already had its alert does not repeat it.
        await client.PatchAsJsonAsync($"/budgets/{budgetId}", new { monthlyLimit = 100 });
        await client.CreateExpenseAsync(categoryId, amount: 1m, expenseDate: InMarch);
        Assert.Equal(expected, (await GetAlertsAsync(client)).Select(a => (a.MonthlyLimit, a.Threshold)));
    }

    [Fact]
    public async Task PatchExpense_HigherAmount_Alerts()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        var expense = await client.CreateExpenseAsync(categoryId, amount: 10m, expenseDate: InMarch);

        await client.PatchAsJsonAsync($"/expenses/{expense.ExpenseId}", new { amount = 90 });

        await AssertThresholdsAsync(client, 80);
    }

    [Fact]
    public async Task PatchExpense_MovedToBudgetedCategory_Alerts()
    {
        var client = await CreateMarchClientAsync();
        var budgetedId = await client.CreateCategoryAsync("Food");
        var otherId = await client.CreateCategoryAsync("Other");
        await CreateBudgetAsync(client, budgetedId, monthlyLimit: 100m);
        var expense = await client.CreateExpenseAsync(otherId, amount: 90m, expenseDate: InMarch);
        await AssertThresholdsAsync(client);

        await client.PatchAsJsonAsync($"/expenses/{expense.ExpenseId}", new { categoryId = budgetedId });

        await AssertThresholdsAsync(client, 80);
    }

    [Theory]
    [InlineData("2026-02-28T23:59:59Z")]
    [InlineData("2026-04-01T00:00:00Z")]
    public async Task CreateExpense_InAnotherMonth_DoesNotAlert(string expenseDate)
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);

        await client.CreateExpenseAsync(categoryId, amount: 500m, expenseDate: expenseDate);

        await AssertThresholdsAsync(client);
    }

    [Fact]
    public async Task CreateExpense_NextMonth_AlertsAgain()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        await client.CreateExpenseAsync(categoryId, amount: 80m, expenseDate: InMarch);

        using var aprilFactory = factory.WithFixedTime(Now.AddMonths(1));
        await aprilFactory.CreateClientFor(client).CreateExpenseAsync(categoryId, amount: 80m, expenseDate: "2026-04-10T12:00:00Z");

        Assert.Equal(["2026-03", "2026-04"], (await GetAlertsAsync(client)).Select(a => a.Month));
    }

    // Each expense is far below 80% on its own. They only reach the thresholds together, so an alert is
    // missed if simultaneous requests cannot see each other, and repeated if they all react to the same total.
    [Fact]
    public async Task CreateExpenses_AtTheSameTime_AlertsExactlyOnceForEachThreshold()
    {
        var client = await CreateMarchClientAsync();

        for (var round = 0; round < 5; round++)
        {
            var categoryId = await client.CreateCategoryAsync($"Category {round}");
            var budgetId = await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);

            await Task.WhenAll(Enumerable.Range(0, 10)
                .Select(_ => client.CreateExpenseAsync(categoryId, amount: 10m, expenseDate: InMarch)));

            var alerts = (await GetAlertsAsync(client)).Where(a => a.BudgetId == budgetId);
            Assert.Equal([(80, 80m), (100, 100m)], alerts.Select(a => (a.Threshold, a.Spent)));
        }
    }

    [Fact]
    public async Task List_OnlyReturnsOwnAlerts()
    {
        var alice = await CreateMarchClientAsync();
        var bob = await CreateMarchClientAsync();
        var categoryId = await alice.CreateCategoryAsync();
        await CreateBudgetAsync(alice, categoryId, monthlyLimit: 100m);
        await alice.CreateExpenseAsync(categoryId, amount: 100m, expenseDate: InMarch);

        Assert.Single(await GetAlertsAsync(alice));
        Assert.Empty(await GetAlertsAsync(bob));
    }

    [Fact]
    public async Task DeleteBudget_RemovesItsAlerts()
    {
        var client = await CreateMarchClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var budgetId = await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        await client.CreateExpenseAsync(categoryId, amount: 100m, expenseDate: InMarch);

        var response = await client.DeleteAsync($"/budgets/{budgetId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await GetAlertsAsync(client));
    }
}
