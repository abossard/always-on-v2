using System.Net;
using AlwaysOn.Orleans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HelloOrleons.Tests;

public class HealthEndpointTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OrleansRegistersConfiguredCosmosChecks(bool usePubSub)
    {
        var builder = WebApplication.CreateSlimBuilder();
        var endpoint = $"AccountEndpoint=http://127.0.0.1:1/;AccountKey={Convert.ToBase64String(new byte[64])}";
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AlwaysOn:GrainStorage:Endpoint"] = endpoint,
            ["AlwaysOn:GrainStorage:Database"] = "state",
            ["AlwaysOn:GrainStorage:Container"] = "grains",
            ["AlwaysOn:Clustering:Endpoint"] = endpoint,
            ["AlwaysOn:Clustering:Database"] = "cluster",
            ["AlwaysOn:Clustering:Container"] = "membership",
            ["AlwaysOn:PubSub:Container"] = usePubSub ? "pubsub" : ""
        });
        builder.AddServiceDefaults();
        builder.AddAlwaysOnOrleans();
        await using var app = builder.Build();
        var checks = app.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value.Registrations.Select(registration => registration.Name).ToArray();

        await Assert.That(checks.Contains("orleans-grain-storage")).IsTrue();
        await Assert.That(checks.Contains("orleans-clustering")).IsTrue();
        await Assert.That(checks.Contains("orleans-pubsub")).IsEqualTo(usePubSub);
    }

    [Test]
    public async Task ProductionLivenessExcludesDependencyChecks()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddServiceDefaults();
        var dependencyAvailable = true;
        builder.Services.AddHealthChecks().AddCheck("dependency", () =>
            dependencyAvailable ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy());
        await using var app = builder.Build();
        app.MapDefaultEndpoints();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        using var initialHealth = await client.GetAsync(new Uri("/health", UriKind.Relative));
        dependencyAvailable = false;
        using var alive = await client.GetAsync(new Uri("/alive", UriKind.Relative));
        using var health = await client.GetAsync(new Uri("/health", UriKind.Relative));

        await Assert.That(initialHealth.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(alive.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(health.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
    }
}
