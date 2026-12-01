using System.Globalization;
using HelloAgents.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace HelloAgents.Tests;

public class StreamQueueTests
{
    [Test]
    public async Task SlowReaderOverflowAbortsConnectionWithoutDroppingPrefix()
    {
        var channel = AgentEndpoints.CreateStreamChannel();
        var context = new DefaultHttpContext();
        var lifetime = new TestLifetimeFeature();
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);

        for (var i = 0; i < 101; i++)
        {
            var message = new ChatMessage(i.ToString(CultureInfo.InvariantCulture), "group", "sender", "👤", SenderType.User, "message", DateTimeOffset.UtcNow);
            AgentEndpoints.EnqueueStreamMessage(channel.Writer, context, message);
        }

        await Assert.That(lifetime.Aborted).IsTrue();
        for (var i = 0; i < 100; i++)
        {
            await Assert.That(channel.Reader.TryRead(out var message)).IsTrue();
            await Assert.That(message!.Id).IsEqualTo(i.ToString(CultureInfo.InvariantCulture));
        }
        await Assert.That(channel.Reader.TryRead(out _)).IsFalse();
    }

    private sealed class TestLifetimeFeature : IHttpRequestLifetimeFeature
    {
        public CancellationToken RequestAborted { get; set; }
        public bool Aborted { get; private set; }
        public void Abort() => Aborted = true;
    }
}
