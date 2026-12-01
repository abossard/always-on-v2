# AlwaysOn.Orleans - Aspire/AKS/Orleans Glue

**This library exists because of Aspire Orleans/Cosmos integration issues.**
When [dotnet/orleans#9730](https://github.com/dotnet/orleans/issues/9730) is fixed,
this library should be deleted and apps should use native Aspire Orleans hosting.

## What it does
- Configures Orleans with K8s hosting, Cosmos clustering, Cosmos grain storage
- Creates dedicated CosmosClients (not Aspire DI) to avoid camelCase JSON conflicts
- Uses Gateway mode to avoid RNTBD SIGSEGV on .NET 10 (ADR-0062)
- Supports dual Cosmos endpoints: stamp-level for clustering, global for grain state
- All config is read from `IConfiguration.GetSection("AlwaysOn")` automatically

## Usage
```csharp
// All config comes from IConfiguration ("AlwaysOn" section)
builder.AddAlwaysOnOrleans(silo =>
{
    // App-specific: streaming, dashboard, etc.
    silo.AddDashboard();
});
```

### Environment variables
```
AlwaysOn__GrainStorage__Endpoint=AccountEndpoint=https://...
AlwaysOn__GrainStorage__Database=mydb
AlwaysOn__GrainStorage__Container=myapp-grainstate
AlwaysOn__GrainStorage__Name=GrainState          # optional, for named providers
AlwaysOn__Clustering__Endpoint=AccountEndpoint=https://...
AlwaysOn__Clustering__Database=orleans
AlwaysOn__Clustering__Container=myapp-cluster
AlwaysOn__PubSub__Container=myapp-pubsub         # optional, for apps with streaming
```

`OrleansCosmosOptions.SectionName` and its `*Key` constants define the configuration
contract; replace `:` with `__` for environment variables. `AlwaysOn` is the only
supported section. Do not use `Orleans__`: it is reserved for Orleans' own provider
configuration, not a compatibility alias.

All six endpoint/database/container values are required. Clustering never falls
back to grain storage, even when both use the same Cosmos account. Missing or empty
values fail startup with the actual configuration key, for example
`AlwaysOn:Clustering:Endpoint`.

Replace the example endpoints and resource names with your provisioned values.
Azure endpoints use `DefaultAzureCredential`; local Aspire supplies the Cosmos
emulator connection string. Resources are created at runtime only in Development;
production resources must already exist.

The same schema is used by HelloOrleons, HelloAgents, and GraphOrleons:
- HelloOrleons uses the default grain storage provider: omit `GrainStorage__Name`
  and `PubSub__Container`.
- HelloAgents uses default grain storage: omit `GrainStorage__Name`, and set
  `PubSub__Container` for streaming.
- GraphOrleons requires `GrainStorage__Name=GrainState` and `PubSub__Container`.

These are only the shared Orleans settings. HelloAgents also requires its
`ConnectionStrings__queuestorage`; GraphOrleons requires its Cosmos, queues, and
Event Hubs connections. Each app's Aspire AppHost supplies those dependencies.
Run each app's existing `*Tests` project to exercise `/health` and grain-backed
routes against the README keys with that app's provisioned resource values.

## Related ADRs
- [ADR-0058: Orleans explicit provider config](../../docs/adr/0058-orleans-explicit-provider-config-DI.md)
- [ADR-0059: Orleans/Cosmos/Aspire known issues](../../docs/adr/0059-orleans-cosmos-aspire-known-issues-DI.md)
- [ADR-0062: Cosmos Gateway mode for SIGSEGV](../../docs/adr/0062-orleans-cosmos-gateway-mode-sigsegv-DI.md)
