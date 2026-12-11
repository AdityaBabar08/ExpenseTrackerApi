using ExpenseTracker.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace ExpenseTracker.Tests.Infrastructure;

// Runs the real API in memory against a real Postgres container that is created for the test run.
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Test-only value. It only ever signs tokens for this in-memory API.
    public const string JwtKey = "integration-test-signing-key-that-is-long-enough";
    public const string JwtIssuer = "ExpenseTrackerApi";
    public const string JwtAudience = "ExpenseTrackerApiUsers";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Any environment other than Development, so the tests never read a developer's user secrets.
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _postgres.GetConnectionString());
        builder.UseSetting("Jwt:Key", JwtKey);

        // No background emails, also when a test uses the Development settings. The email tests turn them on themselves.
        builder.UseSetting("Email:SmtpHost", "");
    }

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // Applying the real migrations also tests that they work on an empty database.
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

// Every test class in this collection shares one API and one database container.
[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Api";
}
