using System.Text.Json;
using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Producer;
using GraphOrleons.Api;

namespace GraphOrleons.Tests;

public class EventHubEventArchiveTests
{
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(6)]
    [Arguments(7)]
    [Arguments(200)]
    public async Task ArchivesEveryPayloadAcrossMultipleBatches(int count)
    {
        await using var producer = new RecordingProducer(3);
        await using var archive = new EventHubEventArchive(producer);
        var payloads = Enumerable.Range(0, count).Select(i => $$"""{"id":{{i}}}""").ToArray();

        await archive.AppendEventsAsync("tenant", "component", payloads);

        var archived = producer.Sent.Select(data =>
        {
            using var envelope = JsonDocument.Parse(data.EventBody);
            return envelope.RootElement.GetProperty("payload").GetString()!;
        }).ToArray();
        await Assert.That(archived.SequenceEqual(payloads)).IsTrue();
        await Assert.That(producer.Sent.Count).IsEqualTo(payloads.Length);
        await Assert.That(producer.SendCount).IsEqualTo((count + 2) / 3);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    public async Task OversizedEventFailsWithoutSendingEmptyBatches(int precedingEvents)
    {
        await using var producer = new RecordingProducer(3) { RejectOversized = true };
        await using var archive = new EventHubEventArchive(producer);
        var payloads = Enumerable.Repeat("""{"id":1}""", precedingEvents)
            .Append("""{"id":"oversized"}""").ToArray();

        await Assert.That(() => archive.AppendEventsAsync("tenant", "component", payloads))
            .Throws<InvalidOperationException>();
        await Assert.That(producer.Sent.Count).IsEqualTo(precedingEvents);
        await Assert.That(producer.SendCount).IsEqualTo(precedingEvents);
    }

    [Test]
    public async Task SendFailureIsPropagated()
    {
        await using var producer = new RecordingProducer(1) { FailSend = true };
        await using var archive = new EventHubEventArchive(producer);

        await Assert.That(() => archive.AppendEventsAsync("tenant", "component", ["1", "2"]))
            .Throws<InvalidOperationException>();
        await Assert.That(producer.SendCount).IsEqualTo(1);
        await Assert.That(producer.Sent.Count).IsEqualTo(0);
    }

    private sealed class RecordingProducer(int batchCapacity) : EventHubProducerClient
    {
        private readonly Dictionary<EventDataBatch, List<EventData>> _batches = [];
        public List<EventData> Sent { get; } = [];
        public int SendCount { get; private set; }
        public bool RejectOversized { get; init; }
        public bool FailSend { get; init; }

        public override ValueTask<EventDataBatch> CreateBatchAsync(CancellationToken cancellationToken = default)
        {
            var events = new List<EventData>();
            var batch = EventHubsModelFactory.EventDataBatch(
                0, events, new CreateBatchOptions(), data =>
                    events.Count < batchCapacity &&
                    (!RejectOversized || !data.EventBody.ToString().Contains("oversized", StringComparison.Ordinal)));
            _batches.Add(batch, events);
            return ValueTask.FromResult(batch);
        }

        public override Task SendAsync(EventDataBatch eventBatch, CancellationToken cancellationToken = default)
        {
            SendCount++;
            if (FailSend) throw new InvalidOperationException("Send failed.");
            Sent.AddRange(_batches[eventBatch]);
            return Task.CompletedTask;
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
