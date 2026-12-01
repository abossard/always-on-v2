using Microsoft.Azure.Cosmos;

namespace GraphOrleons.Api;

public sealed class CosmosGraphStore : IGraphStore
{
    private readonly CosmosClient _client;
    private readonly ILogger<CosmosGraphStore> _logger;
    private readonly string _databaseName;
    private readonly string _containerName;
    private Container? _container;

    public CosmosGraphStore(CosmosClient client, IConfiguration configuration, ILogger<CosmosGraphStore> logger)
    {
        _client = client;
        _logger = logger;
        _databaseName = configuration.GetValue("Storage:CosmosDb:Database", "graphorleons")!;
        _containerName = configuration.GetValue("Storage:CosmosDb:Container", "graphorleons-models")!;
    }

    private Container Container => _container
        ?? throw new InvalidOperationException("CosmosGraphStore not initialized. Call InitializeAsync first.");

    public async Task InitializeAsync()
    {
        var db = _client.GetDatabase(_databaseName);
        _container = db.GetContainer(_containerName);

        // Verify the container is accessible
        await _container.ReadContainerAsync();

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("CosmosGraphStore initialized: database={Database}, container={Container}",
                _databaseName, _containerName);
        }
    }

    // ─── Model Components (per-component documents) ──────────────────

    public async Task<List<ModelComponentDocument>> LoadModelComponentsAsync(string tenantId, string modelId)
    {
        var pk = new PartitionKeyBuilder().Add(tenantId).Add(modelId).Build();
        var query = new QueryDefinition(
            "SELECT * FROM c WHERE c.type = 'ModelComponent' AND c.tenantId = @tenantId AND c.modelId = @modelId")
            .WithParameter("@tenantId", tenantId)
            .WithParameter("@modelId", modelId);

        var results = new List<ModelComponentDocument>();
        using var iterator = Container.GetItemQueryIterator<ModelComponentDocument>(query,
            requestOptions: new QueryRequestOptions { PartitionKey = pk, MaxItemCount = 1000 });

        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync();
            results.AddRange(page);
        }

        return results;
    }

    public async Task SaveModelComponentsAsync(string tenantId, string modelId, IEnumerable<ModelComponentDocument> components)
    {
        var pk = new PartitionKeyBuilder().Add(tenantId).Add(modelId).Build();

        foreach (var chunk in components.Chunk(100))
        {
            var batch = Container.CreateTransactionalBatch(pk);
            foreach (var doc in chunk)
            {
                doc.TenantId = tenantId;
                doc.ModelId = modelId;
                batch.UpsertItem(doc);
            }

            using var response = await batch.ExecuteAsync();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Batch component save failed: {response.StatusCode}");
        }
    }

}
