using GraphOrleons.Api;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace GraphOrleons.Tests;

public class CosmosGraphStoreConfigurationTests
{
    [Test]
    [Arguments("Storage:CosmosDb:Database", null)]
    [Arguments("Storage:CosmosDb:Database", "")]
    [Arguments("Storage:CosmosDb:Database", " ")]
    [Arguments("Storage:CosmosDb:Container", null)]
    [Arguments("Storage:CosmosDb:Container", "")]
    [Arguments("Storage:CosmosDb:Container", " ")]
    public async Task MissingNameIsRejected(string key, string? value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Storage:CosmosDb:Database"] = "custom-database",
            ["Storage:CosmosDb:Container"] = "custom-container"
        };
        settings[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        InvalidOperationException? error = null;
        try
        {
            _ = new CosmosGraphStore(null!, configuration, NullLogger<CosmosGraphStore>.Instance);
        }

        catch (InvalidOperationException ex)
        {
            error = ex;
        }

        await Assert.That(error is not null).IsTrue();
        await Assert.That(error?.Message).Contains(key);
    }
}

[ClassDataSource<AspireFixture>(Shared = SharedType.PerTestSession)]
public class CosmosGraphStoreCustomNameTests(AspireFixture fixture)
{
    [Test]
    public async Task PersistsAndReloadsFromCustomDatabaseAndContainer()
    {
        var client = fixture.StoreClient;
        var databaseName = $"custom-graph-{Guid.NewGuid():N}";
        const string containerName = "custom-models";
        var database = (await client.CreateDatabaseIfNotExistsAsync(databaseName)).Database;
        try
        {
            await database.CreateContainerIfNotExistsAsync(
                new ContainerProperties(containerName, ["/tenantId", "/modelId"]));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:CosmosDb:Database"] = databaseName,
                ["Storage:CosmosDb:Container"] = containerName
            }).Build();

            var store = new CosmosGraphStore(client, configuration, NullLogger<CosmosGraphStore>.Instance);
            await store.InitializeAsync();
            await store.SaveModelComponentsAsync("tenant", "model",
                [new ModelComponentDocument { Id = "custom-component" }]);

            var restartedStore = new CosmosGraphStore(client, configuration, NullLogger<CosmosGraphStore>.Instance);
            await restartedStore.InitializeAsync();
            var components = await restartedStore.LoadModelComponentsAsync("tenant", "model");
            await Assert.That(components.Count).IsEqualTo(1);
            await Assert.That(components[0].Id).IsEqualTo("custom-component");
        }
        finally
        {
            await database.DeleteAsync();
        }
    }
}
