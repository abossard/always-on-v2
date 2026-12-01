using System.Text.Json.Serialization;
using AlwaysOn.Orleans;
using GraphOrleons.Api;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Orleans.Dashboard;

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseKestrelHttpsConfiguration();
builder.AddServiceDefaults();

// Aspire CosmosClient for IGraphStore (camelCase JSON) — separate from Orleans clients
builder.AddAzureCosmosClient("cosmos", configureSettings: settings => settings.DisableHealthChecks = true, configureClientOptions: options =>
{
    options.UseSystemTextJsonSerializerWithOptions = new System.Text.Json.JsonSerializerOptions
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    };
    // Gateway mode avoids RNTBD SIGSEGV on .NET 10 (ADR-0062)
    options.ConnectionMode = ConnectionMode.Gateway;
    var connStr = builder.Configuration.GetConnectionString("cosmos") ?? "";
    if (connStr.Contains("AccountKey=C2y6yDjf5", StringComparison.Ordinal))
    {
        options.LimitToEndpoint = true;
    }
});

// Event Hub for event archival
builder.AddAzureEventHubProducerClient("graphorleons-events", settings => settings.DisableHealthChecks = true);

// Graph storage services
builder.Services.AddSingleton<IGraphStore, CosmosGraphStore>();
builder.Services.AddSingleton<IEventArchive, EventHubEventArchive>();
builder.Services.AddHealthChecks().AddCheck<GraphStorageHealthCheck>(
    "graph-storage", timeout: TimeSpan.FromSeconds(3));

// Grain config
builder.Services.Configure<GrainConfig>(builder.Configuration.GetSection(GrainConfig.Section));

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.AddAlwaysOnOrleans(silo =>
{
    silo.AddDashboard();

    // Stream provider — Azure Queue Storage
    var queueConnStr = builder.Configuration.GetConnectionString("queues");
    if (string.IsNullOrEmpty(queueConnStr))
        throw new InvalidOperationException("ConnectionStrings:queues is required. Set via Aspire WithReference(queues) or env var ConnectionStrings__queues.");

    var queueClient = queueConnStr.StartsWith("http", StringComparison.OrdinalIgnoreCase)
        ? new Azure.Storage.Queues.QueueServiceClient(new Uri(queueConnStr), new Azure.Identity.DefaultAzureCredential())
        : new Azure.Storage.Queues.QueueServiceClient(queueConnStr);
    builder.Services.AddHealthChecks().AddAsyncCheck("tenant-queues", async cancellationToken =>
    {
        await foreach (var _ in queueClient.GetQueuesAsync(cancellationToken: cancellationToken).AsPages(pageSizeHint: 1))
            break;
        return HealthCheckResult.Healthy();
    }, timeout: TimeSpan.FromSeconds(3));

    silo.AddAzureQueueStreams(StreamConstants.ProviderName, ob =>
    {
        ob.ConfigureAzureQueue(q => q.Configure(o =>
        {
            o.QueueServiceClient = queueClient;
            o.QueueNames = ["tenant-stream-0", "tenant-stream-1", "tenant-stream-2", "tenant-stream-3"];
        }));
    });
});

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();

// Initialize Cosmos container (create if not exists)
var graphStore = app.Services.GetRequiredService<IGraphStore>();
if (graphStore is CosmosGraphStore cosmosStore)
{
    await cosmosStore.InitializeAsync();
}

if (app.Environment.IsDevelopment())
    app.UseDeveloperExceptionPage();

app.UseCors();
app.MapDefaultEndpoints();
app.MapEventEndpoints();
app.MapOrleansDashboard("/dashboard");

await app.RunAsync();

namespace GraphOrleons.Api
{
    public partial class Program;
}
