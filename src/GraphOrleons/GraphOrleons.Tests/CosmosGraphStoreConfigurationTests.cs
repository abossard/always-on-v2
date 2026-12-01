using GraphOrleons.Api;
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
