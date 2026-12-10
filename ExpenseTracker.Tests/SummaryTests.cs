using System.Net;
using System.Net.Http.Json;
using ExpenseTracker.Dtos;
using ExpenseTracker.Tests.Infrastructure;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class SummaryTests(ApiFactory factory)
{
    // Each amount is double the last, so a total shows exactly which expenses were counted.
    private static async Task SeedDateEdgeExpensesAsync(HttpClient client, int categoryId)
    {
        await client.CreateExpenseAsync(categoryId, 10m, "2026-02-28T23:59:59Z");
        await client.CreateExpenseAsync(categoryId, 20m, "2026-03-01T00:00:00Z");
        await client.CreateExpenseAsync(categoryId, 40m, "2026-03-31T00:00:00Z");
        await client.CreateExpenseAsync(categoryId, 80m, "2026-03-31T23:59:59Z");
        await client.CreateExpenseAsync(categoryId, 160m, "2026-04-01T00:00:00Z");
    }

    [Theory]
    [InlineData("", 310, 5)]
    [InlineData("?startdate=2026-03-01&enddate=2026-03-31", 140, 3)]
    [InlineData("?startdate=2026-03-01", 300, 4)]
    [InlineData("?enddate=2026-03-31", 150, 4)]
    [InlineData("?startdate=2026-03-31&enddate=2026-03-31", 120, 2)]
    [InlineData("?startdate=2030-01-01", 0, 0)]
    public async Task Summary_DateFilters_IncludeWholeUtcDays(string query, int expectedTotal, int expectedCount)
    {
        var client = await factory.CreateLoggedInClientAsync();
        await SeedDateEdgeExpensesAsync(client, await client.CreateCategoryAsync());

        var summary = await client.GetFromJsonAsync<ExpenseSummaryDto>($"/expenses/summary{query}");

        Assert.Equal(expectedTotal, summary!.TotalAmount);
        Assert.Equal(expectedCount, summary.ExpenseCount);
    }

    [Fact]
    public async Task Summary_NoExpenses_ReturnsZeros()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var summary = await client.GetFromJsonAsync<ExpenseSummaryDto>("/expenses/summary");

        Assert.Equal(0m, summary!.TotalAmount);
        Assert.Equal(0, summary.ExpenseCount);
    }

    [Fact]
    public async Task Summary_ExcludesOtherUsersExpenses()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        await alice.CreateExpenseAsync(await alice.CreateCategoryAsync("Food"), 25m);
        await bob.CreateExpenseAsync(await bob.CreateCategoryAsync("Food"), 1000m);

        var unfiltered = await alice.GetFromJsonAsync<ExpenseSummaryDto>("/expenses/summary");
        var filtered = await alice.GetFromJsonAsync<ExpenseSummaryDto>("/expenses/summary?category=Food");

        Assert.Equal(25m, unfiltered!.TotalAmount);
        Assert.Equal(25m, filtered!.TotalAmount);
    }

    [Theory]
    [InlineData("Food")]
    [InlineData("food")]
    [InlineData("FOOD")]
    public async Task Summary_CategoryFilter_IgnoresCase(string category)
    {
        var client = await factory.CreateLoggedInClientAsync();
        await client.CreateExpenseAsync(await client.CreateCategoryAsync("Food"), 25m);
        await client.CreateExpenseAsync(await client.CreateCategoryAsync("Rent"), 500m);

        var summary = await client.GetFromJsonAsync<ExpenseSummaryDto>($"/expenses/summary?category={category}");

        Assert.Equal(25m, summary!.TotalAmount);
        Assert.Equal(1, summary.ExpenseCount);
    }

    [Fact]
    public async Task Summary_ReturnsTheFiltersItUsed()
    {
        var client = await factory.CreateLoggedInClientAsync();
        await client.CreateCategoryAsync("Food");

        var summary = await client.GetFromJsonAsync<ExpenseSummaryDto>("/expenses/summary?category=Food&startdate=2026-03-01&enddate=2026-03-31");

        Assert.Equal("Food", summary!.Category);
        Assert.Equal(new DateOnly(2026, 3, 1), summary.StartDate);
        Assert.Equal(new DateOnly(2026, 3, 31), summary.EndDate);
    }

    [Fact]
    public async Task Summary_UnknownCategory_ReturnsNotFound()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.GetAsync("/expenses/summary?category=does-not-exist");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Summary_AnotherUsersCategory_ReturnsNotFound()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        await alice.CreateCategoryAsync("Private");

        var response = await bob.GetAsync("/expenses/summary?category=Private");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Summary_StartDateAfterEndDate_ReturnsBadRequest()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.GetAsync("/expenses/summary?startdate=2026-04-02&enddate=2026-04-01");

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("?startdate=not-a-date")]
    [InlineData("?startdate=2026-03-01T10:00:00Z")]
    [InlineData("?enddate=2026-13-45")]
    public async Task Summary_InvalidDateFormat_ReturnsBadRequest(string query)
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.GetAsync($"/expenses/summary{query}");

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }
}
