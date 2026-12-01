using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using HelloAgents.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Hosting;
using Orleans.Streams;
using ChatMessage = HelloAgents.Api.ChatMessage;

namespace HelloAgents.Tests;

public class IntentAdmissionTests
{
    [Test]
    public async Task SupersededResultsNeverReachGroupOrSse()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Host.UseOrleans(silo =>
        {
            silo.UseLocalhostClustering(siloPort: FreePort(), gatewayPort: FreePort());
            silo.AddMemoryGrainStorageAsDefault();
            silo.AddMemoryGrainStorage("PubSubStore");
            silo.AddMemoryStreams("ChatMessages");
        });
        builder.Services.AddSingleton<IChatClient>(_ => new BlockedChatClient());
        builder.Services.AddSingleton<DeploymentRegistry>();
        builder.Services.AddSingleton<ChatClientFactory>();
        builder.Services.AddScoped<GroupLifecycleService>();

        await using var app = builder.Build();
        app.MapAllEndpoints();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(30) };
        var api = new HelloAgentsApi(http);
        var group = await api.CreateGroup("intent admission");
        var agent = await api.CreateAgent("agent", "Test persona");
        var cluster = app.Services.GetRequiredService<IClusterClient>();
        var chatClient = (BlockedChatClient)app.Services.GetRequiredService<IChatClient>();
        await cluster.GetGrain<IChatGroupGrain>(group.Id).SetWorkflowAsync(new WorkflowDefinition
        {
            Id = "disabled", Name = "disabled", Nodes = [], Edges = []
        });
        (await api.AddAgentToGroup(group.Id, agent.Id)).EnsureSuccessStatusCode();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var provider = cluster.GetStreamProvider("ChatMessages");
        var groupStream = provider.GetStream<ChatMessage>(StreamId.Create("group", group.Id));
        var results = provider.GetStream<IntentResult>(StreamId.Create("agent", agent.Id));
        var responseTask = http.GetAsync(new Uri(Routes.GroupStream(group.Id), UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, cts.Token);
        while (!responseTask.IsCompleted)
        {
            await groupStream.OnNextAsync(new ChatMessage(
                Guid.NewGuid().ToString("N"), group.Id, "probe", "", SenderType.System,
                "ready", DateTimeOffset.UtcNow, EventType.Thinking));
            await Task.Delay(100, cts.Token);
        }

        using var response = await responseTask;
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token));
        var events = new List<ChatMessage>();

        (await api.SendMessage(group.Id, "user", "input A")).EnsureSuccessStatusCode();
        var first = await ReadUntil(reader, events, m => m.EventType == EventType.Thinking && m.SenderName == "agent", cts.Token);
        var a = first.Id["thinking-".Length..];
        await chatClient.WaitForCallAsync(cts.Token);
        (await api.SendMessage(group.Id, "user", "input B")).EnsureSuccessStatusCode();
        var second = await ReadUntil(reader, events, m => m.EventType == EventType.Thinking && m.SenderName == "agent" && m.Id != first.Id, cts.Token);
        var b = second.Id["thinking-".Length..];
        await chatClient.WaitForCallAsync(cts.Token);

        await results.OnNextAsync(new IntentResult(group.Id, "stale partial", a, IntentType.Response, IsPartial: true));
        await results.OnNextAsync(new IntentResult(group.Id, "", a, IntentType.Response, Failed: true));
        await results.OnNextAsync(new IntentResult(group.Id, "stale final", a, IntentType.Response));
        await results.OnNextAsync(new IntentResult(group.Id, "reflection", b, IntentType.Reflection));
        await results.OnNextAsync(new IntentResult(group.Id, "current partial", b, IntentType.Response, IsPartial: true));
        await ReadUntil(reader, events, m => m.Content == "current partial", cts.Token);
        await results.OnNextAsync(new IntentResult(group.Id, "current final", b, IntentType.Response));
        await ReadUntil(reader, events, m => m.Content == "current final", cts.Token);

        await results.OnNextAsync(new IntentResult(group.Id, "duplicate final", b, IntentType.Response));
        (await api.SendMessage(group.Id, "user", "input C")).EnsureSuccessStatusCode();
        var third = await ReadUntil(reader, events, m => m.EventType == EventType.Thinking && m.SenderName == "agent" && m.Id != first.Id && m.Id != second.Id, cts.Token);
        var c = third.Id["thinking-".Length..];
        await results.OnNextAsync(new IntentResult(group.Id, "barrier", c, IntentType.Response, IsPartial: true));
        await ReadUntil(reader, events, m => m.Content == "barrier", cts.Token);

        await Assert.That(events.Any(m => m.Content is "stale partial" or "stale final" or "duplicate final" || m.Content.Contains("couldn't respond", StringComparison.Ordinal))).IsFalse();
        await Assert.That(events.Count(m => m.Content == "current final")).IsEqualTo(1);
        await Assert.That((await api.GetAgent(agent.Id)).ReflectionJournal).IsEqualTo("reflection");

        await results.OnNextAsync(new IntentResult(group.Id, "", c, IntentType.Response, Failed: true));
        await ReadUntil(reader, events, m => m.Content.Contains("couldn't respond", StringComparison.Ordinal), cts.Token);
        await Assert.That(events.Count(m => m.Content.Contains("couldn't respond", StringComparison.Ordinal))).IsEqualTo(1);

        ChatGroupDetail actual;
        do
        {
            actual = await api.GetGroup(group.Id);
            if (actual.Messages.Any(m => m.Content == "barrier") &&
                actual.Messages.Any(m => m.Content.Contains("couldn't respond", StringComparison.Ordinal)))
                break;
            await Task.Delay(100, cts.Token);
        } while (true);

        await Assert.That(actual.Messages.Any(m => m.Content is "stale partial" or "stale final" or "duplicate final")).IsFalse();
        await Assert.That(actual.Messages.Count(m => m.Content == "current final")).IsEqualTo(1);
        await Assert.That(actual.Messages.Count(m => m.Content.Contains("couldn't respond", StringComparison.Ordinal))).IsEqualTo(1);
    }

    private static async Task<ChatMessage> ReadUntil(StreamReader reader, List<ChatMessage> events, Func<ChatMessage, bool> predicate, CancellationToken cancellationToken)
    {
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
                throw new EndOfStreamException();
            if (!line.StartsWith("data: ", StringComparison.Ordinal))
                continue;
            var message = JsonSerializer.Deserialize<ChatMessage>(line[6..], JsonSerializerOptions.Web)!;
            events.Add(message);
            if (predicate(message))
                return message;
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class BlockedChatClient : IChatClient
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Channel<bool> _calls = Channel.CreateUnbounded<bool>();

        public async Task WaitForCallAsync(CancellationToken cancellationToken) => await _calls.Reader.ReadAsync(cancellationToken);

        public void Dispose()
        {
            _stop.Cancel();
            _stop.Dispose();
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await _calls.Writer.WriteAsync(true, cancellationToken);
            await Task.Delay(Timeout.InfiniteTimeSpan, _stop.Token);
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
    }
}
