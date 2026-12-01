using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace GraphOrleons.Api;

// ─── Storage Interfaces ────────────────────────────────────────────

public interface IGraphStore
{
    // Model components (per-component documents)
    Task<List<ModelComponentDocument>> LoadModelComponentsAsync(string tenantId, string modelId);
    Task SaveModelComponentsAsync(string tenantId, string modelId, IEnumerable<ModelComponentDocument> components);
}

public interface IEventArchive
{
    Task AppendEventAsync(string tenantId, string componentName, string payloadJson);
    Task AppendEventsAsync(string tenantId, string componentName, IReadOnlyList<string> payloadsJson);
}

// ─── Document POCOs (Cosmos DB) ────────────────────────────────────

public sealed class ModelComponentDocument
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("tenantId")]
    public string TenantId { get; set; } = "";

    [JsonPropertyName("modelId")]
    public string ModelId { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "ModelComponent";

    [JsonPropertyName("edges")]
    public Collection<ModelEdgeData> Edges { get; init; } = [];
}

public sealed class ModelEdgeData
{
    [JsonPropertyName("target")]
    public string Target { get; set; } = "";

    [JsonPropertyName("impact")]
    public string Impact { get; set; } = "None";
}
