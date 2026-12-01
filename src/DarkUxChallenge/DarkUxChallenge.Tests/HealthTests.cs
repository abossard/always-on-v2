using System.Net;
using System.Net.Http.Json;
using DarkUxChallenge.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace DarkUxChallenge.Tests;

public class HealthTests
{
    [Test]
    [Arguments("InMemory", false)]
    [Arguments("CosmosDb", true)]
    public async Task StorageReadinessFollowsConfiguredProvider(string provider, bool hasCosmosCheck)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Provider"] = provider,
            ["CosmosDb:Endpoint"] = "https://localhost:8081"
        }).Build();
        var services = new ServiceCollection();
        services.AddUserStorage(configuration);
        using var serviceProvider = services.BuildServiceProvider();
        var checks = serviceProvider.GetService<IOptions<HealthCheckServiceOptions>>()?.Value.Registrations;

        await Assert.That(checks?.Any(check => check.Name == "user-storage") ?? false).IsEqualTo(hasCosmosCheck);
    }

    [Test]
    public async Task UnavailableCosmosDoesNotMakeProcessDead()
    {
        await using var rootFactory = new WebApplicationFactory<DarkUxChallenge.Api.Program>();
        await using var factory = rootFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserStore>();
                services.RemoveAll<CosmosClient>();
                services.AddSingleton(_ => new CosmosClient(
                    $"AccountEndpoint=http://127.0.0.1:1/;AccountKey={Convert.ToBase64String(new byte[64])}",
                    new CosmosClientOptions { ConnectionMode = ConnectionMode.Gateway }));
                services.AddSingleton<IUserStore, CosmosUserStore>();
                services.AddHealthChecks().AddCheck<CosmosUserStorageHealthCheck>(
                    "user-storage", timeout: TimeSpan.FromSeconds(3));
            });
        });
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);

        using var alive = await client.GetAsync(new Uri("/alive", UriKind.Relative));
        using var health = await client.GetAsync(new Uri("/health", UriKind.Relative));
        bool operationSucceeded;
        try
        {
            using var operation = await client.PostAsJsonAsync(new Uri("/api/users", UriKind.Relative), new { displayName = "test" });
            operationSucceeded = operation.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            operationSucceeded = false;
        }

        await Assert.That(alive.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(health.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        await Assert.That(operationSucceeded).IsFalse();
    }

    [Test]
    public async Task InMemoryStorageRemainsReady()
    {
        await using var rootFactory = new WebApplicationFactory<DarkUxChallenge.Api.Program>();
        await using var factory = rootFactory.WithWebHostBuilder(
            builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient();
        using var alive = await client.GetAsync(new Uri("/alive", UriKind.Relative));
        using var health = await client.GetAsync(new Uri("/health", UriKind.Relative));

        await Assert.That(alive.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(health.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }
}
