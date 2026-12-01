using Orleans.Streams;

namespace HelloAgents.Api;

public sealed class UserMessageIngress(IClusterClient clusterClient)
{
    public async Task<ChatMessage> SendAsync(string groupId, string senderName, string content)
    {
        var message = new ChatMessage(
            Guid.NewGuid().ToString("N"),
            groupId,
            senderName,
            "👤",
            SenderType.User,
            content,
            DateTimeOffset.UtcNow);

        var stream = clusterClient.GetStreamProvider("ChatMessages")
            .GetStream<ChatMessage>(StreamId.Create("group", groupId));
        await stream.OnNextAsync(message);
        await clusterClient.GetGrain<IChatGroupGrain>(groupId).RaiseEventAsync(content);

        return message;
    }
}
