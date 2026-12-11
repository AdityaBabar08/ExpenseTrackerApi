using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class AuthTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Register_ValidUser_ReturnsUserWithoutPassword()
    {
        var user = TestHelpers.NewUser();

        var response = await _client.RegisterAsync(user);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(user.Username, body.GetProperty("username").GetString());
        Assert.Equal(user.Email, body.GetProperty("email").GetString());
        Assert.DoesNotContain(user.Password, body.GetRawText());
        Assert.False(body.TryGetProperty("passwordHash", out _));
    }

    [Fact]
    public async Task Register_InvalidFields_ReturnsAllValidationErrors()
    {
        var response = await _client.PostAsJsonAsync("/register", new { username = "a", password = "short", email = "not-an-email" });

        await response.AssertValidationErrorAsync("Username", "Password", "Email");
    }

    [Fact]
    public async Task Register_DuplicateUsername_ReturnsConflict()
    {
        var user = TestHelpers.NewUser();
        await _client.RegisterAsync(user);

        var response = await _client.RegisterAsync(user with { Email = $"other-{user.Email}" });

        await response.AssertProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Register_DuplicateEmail_ReturnsConflict()
    {
        var user = TestHelpers.NewUser();
        await _client.RegisterAsync(user);

        var response = await _client.RegisterAsync(user with { Username = $"other-{user.Username}" });

        await response.AssertProblemAsync(HttpStatusCode.Conflict);
    }

    // BCrypt hashing is slow, so these requests all pass the "already exists" check before any of them
    // saves. The unique index has to reject the rest, and that must be a 409 and not a 500.
    [Fact]
    public async Task Register_SimultaneousDuplicates_CreatesOneUserAndNeverReturns500()
    {
        var user = TestHelpers.NewUser();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => factory.CreateClient().RegisterAsync(user)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
    }

    [Fact]
    public async Task Login_CorrectPassword_ReturnsTokenThatWorks()
    {
        var user = TestHelpers.NewUser();
        await _client.RegisterAsync(user);

        var response = await _client.LoginAsync(user.Username, user.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("tokenString").GetString());
        var protectedResponse = await _client.GetAsync("/expenses");
        Assert.Equal(HttpStatusCode.OK, protectedResponse.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_ReturnsUnauthorized()
    {
        var user = TestHelpers.NewUser();
        await _client.RegisterAsync(user);

        var response = await _client.LoginAsync(user.Username, "wrong-password");

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_UnknownUser_ReturnsUnauthorized()
    {
        var response = await _client.LoginAsync("user-that-does-not-exist", "some-password");

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_MissingFields_ReturnsValidationErrors()
    {
        var response = await _client.PostAsJsonAsync("/login", new { });

        await response.AssertValidationErrorAsync("Username", "Password");
    }

    [Theory]
    [InlineData("GET", "/categories")]
    [InlineData("POST", "/categories")]
    [InlineData("PATCH", "/categories/1")]
    [InlineData("DELETE", "/categories/1")]
    [InlineData("GET", "/expenses")]
    [InlineData("GET", "/expenses/1")]
    [InlineData("POST", "/expenses")]
    [InlineData("PATCH", "/expenses/1")]
    [InlineData("DELETE", "/expenses/1")]
    [InlineData("GET", "/expenses/summary")]
    [InlineData("GET", "/budgets")]
    [InlineData("GET", "/budgets/1")]
    [InlineData("GET", "/budgets/alerts")]
    [InlineData("POST", "/budgets")]
    [InlineData("PATCH", "/budgets/1")]
    [InlineData("DELETE", "/budgets/1")]
    public async Task ProtectedEndpoints_NoToken_ReturnUnauthorized(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await _client.SendAsync(request);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProtectedEndpoint_TokenSignedWithWrongKey_ReturnsUnauthorized()
    {
        var token = CreateToken("a-different-signing-key-that-is-also-long-enough", DateTime.UtcNow.AddHours(1));
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.GetAsync("/expenses");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_ExpiredToken_ReturnsUnauthorized()
    {
        var token = CreateToken(ApiFactory.JwtKey, DateTime.UtcNow.AddHours(-1));
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.GetAsync("/expenses");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string CreateToken(string key, DateTime expires)
    {
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: ApiFactory.JwtIssuer,
            audience: ApiFactory.JwtAudience,
            claims: [new Claim(ClaimTypes.NameIdentifier, "1")],
            notBefore: expires.AddHours(-2),
            expires: expires,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
