using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseTracker.Tests.Infrastructure;

// A clock that only moves when a test moves it.
public class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan time) => _now += time;
}

public static class FixedTimeExtensions
{
    // The same API and database, but with the clock stopped at the given time.
    public static WebApplicationFactory<Program> WithFixedTime(this ApiFactory factory, DateTimeOffset now) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(now.ToUniversalTime()))));

    // Creates a client for this API that is logged in as the same user as another client.
    public static HttpClient CreateClientFor(this WebApplicationFactory<Program> factory, HttpClient loggedInClient)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = loggedInClient.DefaultRequestHeaders.Authorization;
        return client;
    }
}
