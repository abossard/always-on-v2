using System.Diagnostics.Metrics;
using HelloAgents.Api;
using HelloAgents.Api.Grains;
using HelloAgents.Api.Telemetry;
using Orleans.Runtime;

namespace HelloAgents.Tests;

public class RegistryMetricsTests
{
    [Test]
    public async Task RegistriesOptOutOfIdleCollection()
    {
        await Assert.That(Attribute.IsDefined(typeof(GroupRegistryGrain), typeof(Orleans.KeepAliveAttribute))).IsTrue();
        await Assert.That(Attribute.IsDefined(typeof(AgentRegistryGrain), typeof(Orleans.KeepAliveAttribute))).IsTrue();
    }

    [Test]
    public async Task RegistriesHydrateAndClearTheirContributions()
    {
        var measurements = new Dictionary<string, long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "HelloAgents.App")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((instrument, value, _, _) => measurements[instrument.Name] = value);
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
            measurements[instrument.Name] = measurements.GetValueOrDefault(instrument.Name) + value);
        listener.Start();
        AppMetrics.SetActiveGroups(0);
        AppMetrics.SetActiveAgents(0);

        var groupState = new RegistryState();
        var agentState = new RegistryState();
        groupState.State.Entries.Add("1", "one");
        groupState.State.Entries.Add("2", "two");
        groupState.State.Entries.Add("3", "three");
        agentState.State.Entries.Add("1", "one");
        var groups = new GroupRegistryGrain(groupState);
        var agents = new AgentRegistryGrain(agentState);

        await groups.OnActivateAsync(CancellationToken.None);
        await agents.OnActivateAsync(CancellationToken.None);
        await groups.ListAsync();
        await agents.ListAsync();
        listener.RecordObservableInstruments();
        await Assert.That(measurements["helloagents.groups.active"]).IsEqualTo(3);
        await Assert.That(measurements["helloagents.agents.active"]).IsEqualTo(1);
        await Assert.That(measurements.GetValueOrDefault("helloagents.groups.created.total")).IsEqualTo(0);
        await Assert.That(measurements.GetValueOrDefault("helloagents.groups.deleted.total")).IsEqualTo(0);
        await Assert.That(measurements.GetValueOrDefault("helloagents.agents.created.total")).IsEqualTo(0);
        await Assert.That(measurements.GetValueOrDefault("helloagents.agents.deleted.total")).IsEqualTo(0);

        await groups.RegisterAsync("4", "four");
        await agents.RegisterAsync("2", "two");
        listener.RecordObservableInstruments();
        await Assert.That(measurements["helloagents.groups.active"]).IsEqualTo(4);
        await Assert.That(measurements["helloagents.agents.active"]).IsEqualTo(2);

        await groups.UnregisterAsync("1");
        await agents.UnregisterAsync("1");
        listener.RecordObservableInstruments();
        await Assert.That(measurements["helloagents.groups.active"]).IsEqualTo(3);
        await Assert.That(measurements["helloagents.agents.active"]).IsEqualTo(1);
        await Assert.That(measurements["helloagents.groups.created.total"]).IsEqualTo(1);
        await Assert.That(measurements["helloagents.groups.deleted.total"]).IsEqualTo(1);
        await Assert.That(measurements["helloagents.agents.created.total"]).IsEqualTo(1);
        await Assert.That(measurements["helloagents.agents.deleted.total"]).IsEqualTo(1);

        await groups.OnDeactivateAsync(default, CancellationToken.None);
        await agents.OnDeactivateAsync(default, CancellationToken.None);
        listener.RecordObservableInstruments();
        await Assert.That(measurements["helloagents.groups.active"]).IsEqualTo(0);
        await Assert.That(measurements["helloagents.agents.active"]).IsEqualTo(0);

        groups = new GroupRegistryGrain(groupState);
        agents = new AgentRegistryGrain(agentState);
        await groups.OnActivateAsync(CancellationToken.None);
        await agents.OnActivateAsync(CancellationToken.None);
        listener.RecordObservableInstruments();
        await Assert.That(measurements["helloagents.groups.active"]).IsEqualTo(3);
        await Assert.That(measurements["helloagents.agents.active"]).IsEqualTo(1);
        await Assert.That(measurements["helloagents.groups.created.total"]).IsEqualTo(1);
        await Assert.That(measurements["helloagents.agents.created.total"]).IsEqualTo(1);
        await groups.OnDeactivateAsync(default, CancellationToken.None);
        await agents.OnDeactivateAsync(default, CancellationToken.None);
    }

    private sealed class RegistryState : IPersistentState<RegistryGrainState>
    {
        public RegistryGrainState State { get; set; } = new();
        public string? Etag { get; set; }
        public bool RecordExists => true;
        public Task ClearStateAsync() => Task.CompletedTask;
        public Task ReadStateAsync() => Task.CompletedTask;
        public Task WriteStateAsync() => Task.CompletedTask;
    }
}
