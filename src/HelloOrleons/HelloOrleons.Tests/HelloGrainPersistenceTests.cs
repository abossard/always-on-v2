using HelloOrleons.Api;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace HelloOrleons.Tests;

public sealed class HelloGrainPersistenceTests
{
    [Test]
    public async Task SayHelloWaitsForWriteAndPropagatesFailure()
    {
        var state = new PendingState();
        var grain = new HelloGrain(state, Options.Create(new GrainConfig()));

        async Task SayHello() => await grain.SayHello();
        var response = SayHello();

        await Assert.That(state.WriteCalls).IsEqualTo(1);
        await Assert.That(state.State.Count).IsEqualTo(1);
        await Assert.That(response.IsCompleted).IsFalse();

        var failure = new InvalidOperationException("Storage write failed");
        state.WriteCompletion.SetException(failure);
        Exception? observed = null;
        try
        {
            await response;
        }
        catch (InvalidOperationException exception)
        {
            observed = exception;
        }

        await Assert.That(observed).IsSameReferenceAs(failure);
    }

    private sealed class PendingState : IPersistentState<HelloGrainState>
    {
        public HelloGrainState State { get; set; } = new();
        public string? Etag => null;
        public bool RecordExists => false;
        public int WriteCalls { get; private set; }
        public TaskCompletionSource WriteCompletion { get; } = new();

        public Task WriteStateAsync()
        {
            WriteCalls++;
            return WriteCompletion.Task;
        }

        public Task ReadStateAsync() => throw new NotSupportedException();
        public Task ClearStateAsync() => throw new NotSupportedException();
    }
}
