using System.Net;
using System.Net.Sockets;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class HealthTests(ApiFactory factory)
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task DatabaseAvailable_NoToken_ReturnsHealthy(string path)
    {
        var response = await factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/health/live", HttpStatusCode.OK, "Healthy")]
    [InlineData("/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy")]
    public async Task DatabaseUnavailable_OnlyReadyFails(string path, HttpStatusCode expectedStatus, string expectedBody)
    {
        using var brokenFactory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Port=1;Database=x;Username=x;Password=x"));

        var response = await brokenFactory.CreateClient().GetAsync(path);

        Assert.Equal(expectedStatus, response.StatusCode);

        // Nothing but the status, so the reason is never shown to the public.
        Assert.Equal(expectedBody, await response.Content.ReadAsStringAsync());
    }

    // A server that accepts connections and never answers, like a frozen database.
    [Fact]
    public async Task DatabaseHangs_ReadyFailsInsteadOfHanging()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var hangingFactory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:DefaultConnection", $"Host=127.0.0.1;Port={port};Database=x;Username=x;Password=x"));

        var response = await hangingFactory.CreateClient().GetAsync("/health/ready").WaitAsync(TimeSpan.FromSeconds(12));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
