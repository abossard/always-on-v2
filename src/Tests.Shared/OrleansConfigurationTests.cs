using AlwaysOn.Orleans;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AlwaysOn.Tests;

public sealed class OrleansConfigurationTests
{
    [Test]
    [Arguments("GrainStorage:Endpoint")]
    [Arguments("GrainStorage:Database")]
    [Arguments("GrainStorage:Container")]
    [Arguments("Clustering:Endpoint")]
    [Arguments("Clustering:Database")]
    [Arguments("Clustering:Container")]
    public async Task MissingSettingNamesAcceptedKey(string setting)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AlwaysOn:GrainStorage:Endpoint"] = "https://localhost:8081",
            ["AlwaysOn:GrainStorage:Database"] = "mydb",
            ["AlwaysOn:GrainStorage:Container"] = "myapp-grainstate",
            ["AlwaysOn:Clustering:Endpoint"] = "https://localhost:8081",
            ["AlwaysOn:Clustering:Database"] = "orleans",
            ["AlwaysOn:Clustering:Container"] = "myapp-cluster",
            [$"AlwaysOn:{setting}"] = ""
        });

        var exception = Assert.Throws<ArgumentException>(() => builder.AddAlwaysOnOrleans());
        await Assert.That(exception.ParamName).IsEqualTo($"AlwaysOn:{setting}");
    }

    [Test]
    public async Task OptionsBindFromAuthoritativeSection()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [OrleansCosmosOptions.GrainStorageEndpointKey] = "https://localhost:8081",
            [OrleansCosmosOptions.GrainStorageDatabaseKey] = "global",
            [OrleansCosmosOptions.GrainStorageContainerKey] = "state",
            [OrleansCosmosOptions.GrainStorageNameKey] = "GrainState",
            [OrleansCosmosOptions.ClusteringEndpointKey] = "https://localhost:8082",
            [OrleansCosmosOptions.ClusteringDatabaseKey] = "stamp",
            [OrleansCosmosOptions.ClusteringContainerKey] = "cluster",
            [OrleansCosmosOptions.PubSubContainerKey] = "pubsub"
        });
        builder.AddAlwaysOnOrleans();
        using var host = builder.Build();
        var options = host.Services.GetRequiredService<IOptions<OrleansCosmosOptions>>().Value;

        await Assert.That(options.GrainStorage.Endpoint).IsEqualTo("https://localhost:8081");
        await Assert.That(options.GrainStorage.Database).IsEqualTo("global");
        await Assert.That(options.GrainStorage.Container).IsEqualTo("state");
        await Assert.That(options.GrainStorage.Name).IsEqualTo("GrainState");
        await Assert.That(options.Clustering.Endpoint).IsEqualTo("https://localhost:8082");
        await Assert.That(options.Clustering.Database).IsEqualTo("stamp");
        await Assert.That(options.Clustering.Container).IsEqualTo("cluster");
        await Assert.That(options.PubSub!.Container).IsEqualTo("pubsub");
    }

    [Test]
    public async Task ReadmePublishesOnlyAlwaysOnKeys()
    {
        var keys = ReadmeOrleansConfiguration.EnvironmentKeys();
        await Assert.That(keys.Length).IsEqualTo(8);
        string[] contractKeys =
        [
            OrleansCosmosOptions.GrainStorageEndpointKey,
            OrleansCosmosOptions.GrainStorageDatabaseKey,
            OrleansCosmosOptions.GrainStorageContainerKey,
            OrleansCosmosOptions.GrainStorageNameKey,
            OrleansCosmosOptions.ClusteringEndpointKey,
            OrleansCosmosOptions.ClusteringDatabaseKey,
            OrleansCosmosOptions.ClusteringContainerKey,
            OrleansCosmosOptions.PubSubContainerKey
        ];
        await Assert.That(keys).IsEquivalentTo(contractKeys
            .Select(key => key.Replace(":", "__", StringComparison.Ordinal)));
    }
}

public static class ReadmeOrleansConfiguration
{
    public static string[] EnvironmentKeys()
    {
        using var stream = typeof(ReadmeOrleansConfiguration).Assembly
            .GetManifestResourceStream("OrleansConfiguration.Readme")!;
        using var reader = new StreamReader(stream);
        var example = reader.ReadToEnd().Split("### Environment variables", StringSplitOptions.None)[1]
            .Split("```", StringSplitOptions.None)[1];
        return example.Split('\n')
            .Where(line => line.Contains("__", StringComparison.Ordinal) && line.Contains('=', StringComparison.Ordinal))
            .Select(line => line.Split('=', 2)[0])
            .ToArray();
    }

    public static void ConfigureApi(IDistributedApplicationBuilder builder)
    {
        var api = builder.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "api");
        api.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
        {
            // Copy the README's keys, substituting this app's provisioned Cosmos values.
            var settings = context.EnvironmentVariables
                .Where(pair => pair.Key.StartsWith("AlwaysOn__", StringComparison.Ordinal))
                .ToDictionary(pair => pair.Key["AlwaysOn__".Length..], pair => pair.Value);
            foreach (var setting in settings)
                context.EnvironmentVariables.Remove($"AlwaysOn__{setting.Key}");

            foreach (var key in EnvironmentKeys())
            {
                var suffix = key[(key.IndexOf("__", StringComparison.Ordinal) + 2)..];
                if (settings.TryGetValue(suffix, out var value))
                    context.EnvironmentVariables[key] = value;
            }
        }));
    }
}
