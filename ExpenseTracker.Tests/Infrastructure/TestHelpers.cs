using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseTracker.DTOs;

namespace ExpenseTracker.Tests.Infrastructure;

public record Problem(int Status, string? Detail, Dictionary<string, string[]>? Errors);

public record TestUser(string Username, string Email, string Password);

public static class TestHelpers
{
    // Tests share one database, so every test gets its own user and its own data.
    public static TestUser NewUser()
    {
        var id = Guid.NewGuid().ToString("N")[..16];
        return new TestUser($"user_{id}", $"{id}@example.test", $"password-{id}");
    }

    public static Task<HttpResponseMessage> RegisterAsync(this HttpClient client, TestUser user) =>
        client.PostAsJsonAsync("/register", new { username = user.Username, email = user.Email, password = user.Password });

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient client, string username, string password) =>
        client.PostAsJsonAsync("/login", new { username, password });

    // Registers and logs in a new user through the API, and returns a client that sends their token.
    public static async Task<HttpClient> CreateLoggedInClientAsync(this ApiFactory factory, TestUser? user = null)
    {
        var client = factory.CreateClient();
        user ??= NewUser();

        var registerResponse = await client.RegisterAsync(user);
        registerResponse.EnsureSuccessStatusCode();

        var loginResponse = await client.LoginAsync(user.Username, user.Password);
        loginResponse.EnsureSuccessStatusCode();

        var login = await loginResponse.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("tokenString").GetString());
        return client;
    }

    public static async Task<int> CreateCategoryAsync(this HttpClient client, string name = "Food")
    {
        var response = await client.PostAsJsonAsync("/categories", new { categoryName = name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var category = await response.Content.ReadFromJsonAsync<JsonElement>();
        return category.GetProperty("categoryId").GetInt32();
    }

    public static async Task<ExpenseResponseDto> CreateExpenseAsync(this HttpClient client, int categoryId, decimal amount = 10m, string expenseDate = "2026-03-15T12:00:00Z")
    {
        var response = await client.PostAsJsonAsync("/expenses", new { title = "Test expense", amount, expenseDate, categoryId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<ExpenseResponseDto>())!;
    }

    // Checks the status code and the shared error format, and returns the error for further checks.
    public static async Task<Problem> AssertProblemAsync(this HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<Problem>();
        Assert.NotNull(problem);
        Assert.Equal((int)expectedStatus, problem.Status);
        return problem;
    }

    public static async Task AssertValidationErrorAsync(this HttpResponseMessage response, params string[] expectedFields)
    {
        var problem = await response.AssertProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotNull(problem.Errors);
        Assert.Equal(expectedFields.Order(), problem.Errors.Keys.Order());
    }
}
