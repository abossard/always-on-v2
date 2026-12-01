using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using GraphOrleons.AppHost;

namespace GraphOrleons.Tests;

public class ComponentPersistenceTests
{
    [Test]
    [NotInParallel]
    public async Task DuplicateEventCountSurvivesApiRestart()
    {
        var builder = await DistributedApplicationTestingBuilder
            .CreateAsync<Projects.GraphOrleons_AppHost>();
        builder.CreateResourceBuilder<ProjectResource>(ResourceNames.Api)
            .WithEnvironment("Grain__FlushIntervalSeconds", "1");

        await using var app = await builder.BuildAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await app.StartAsync(cts.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.Api, cts.Token);
        using var client = app.CreateHttpClient(ResourceNames.Api);
        var api = new GraphOrleonsApi(client);
        var tenant = $"persistence-{Guid.NewGuid():N}";
        const string component = "component";
        var payload = new { status = "online" };

        await api.PostEvent(tenant, component, payload);
        await Task.Delay(TimeSpan.FromSeconds(3), cts.Token);
        await RestartApi(app, cts.Token);

        var first = await api.GetComponentDetail(tenant, component);
        await Assert.That(first.GetProperty("totalCount").GetInt32()).IsEqualTo(1);
        await api.PostEvent(tenant, component, payload);
        var second = await api.GetComponentDetail(tenant, component);
        await Assert.That(second.GetProperty("totalCount").GetInt32()).IsEqualTo(2);
        await Assert.That(second.GetProperty("lastEffectiveUpdate").GetString())
            .IsEqualTo(first.GetProperty("lastEffectiveUpdate").GetString());
        await Assert.That(second.GetProperty("properties")[0].GetProperty("lastUpdated").GetString())
            .IsEqualTo(first.GetProperty("properties")[0].GetProperty("lastUpdated").GetString());

        await Task.Delay(TimeSpan.FromSeconds(3), cts.Token);
        await RestartApi(app, cts.Token);
        var restored = await api.GetComponentDetail(tenant, component);
        await Assert.That(restored.GetProperty("totalCount").GetInt32()).IsEqualTo(2);
        await Assert.That(restored.GetProperty("lastEffectiveUpdate").GetString())
            .IsEqualTo(first.GetProperty("lastEffectiveUpdate").GetString());
    }

    private static async Task RestartApi(DistributedApplication app, CancellationToken cancellationToken)
    {
        var stopped = await app.ResourceCommands.ExecuteCommandAsync(
            ResourceNames.Api, KnownResourceCommands.StopCommand, cancellationToken);
        await Assert.That(stopped.Success).IsTrue();
        await app.ResourceNotifications.WaitForResourceAsync(
            ResourceNames.Api, KnownResourceStates.TerminalStates, cancellationToken);
        var started = await app.ResourceCommands.ExecuteCommandAsync(
            ResourceNames.Api, KnownResourceCommands.StartCommand, cancellationToken);
        await Assert.That(started.Success).IsTrue();
        await app.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.Api, cancellationToken);
    }
}
