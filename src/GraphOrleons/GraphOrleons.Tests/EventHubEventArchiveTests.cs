using System.Text.Json;
using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Producer;
using GraphOrleons.Api;

namespace GraphOrleons.Tests;

public class EventHubEventArchiveTests
{
    [Test]
    public async Task ArchivesEveryPayloadAcrossMultipleBatches()
    {
        await using var producer = new RecordingProducer(3);
        await using var archive = new EventHubEventArchive(producer);
        var payloads = Enumerable.Range(0, 200).Select(i => $$"""{"id":{{i}}}""").ToArray();

        await archive.AppendEventsAsync("tenant", "component", payloads);

        var archived = producer.Sent.Select(data =>
        {
            using var envelope = JsonDocument.Parse(data.EventBody);
            return envelope.RootElement.GetProperty("payload").GetString()!;
        }).ToArray();
        await Assert.That(archived).IsEquivalentTo(payloads);
        await Assert.That(producer.Sent.Count).IsEqualTo(payloads.Length);
    }

    private sealed class RecordingProducer(int batchCapacity) : EventHubProducerClient
    {
        private readonly Dictionary<EventDataBatch, List<EventData>> _batches = [];
        public List<EventData> Sent { get; } = [];

        public override ValueTask<EventDataBatch> CreateBatchAsync(CancellationToken cancellationToken = default)
        {
            var events = new List<EventData>();
            var batch = EventHubsModelFactory.EventDataBatch(
                0, events, new CreateBatchOptions(), _ => events.Count < batchCapacity);
            _batches.Add(batch, events);
            return ValueTask.FromResult(batch);
        }

        public override Task SendAsync(EventDataBatch eventBatch, CancellationToken cancellationToken = default)
        {
            Sent.AddRange(_batches[eventBatch]);
            return Task.CompletedTask;
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
