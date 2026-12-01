param apps array
param baseName string
param location string
param cosmosAccountName string
param cosmosAutoscaleMaxThroughput int
param cosmosMode string
param appInsightsId string
param eventHubsNamespaceName string
param eventHubEndpoint string
param cosmosAppRoleId string

module appInfra 'app-infra.bicep' = [for app in apps: {
  name: 'deploy-app-${app.name}'
  params: {
    baseName: baseName
    location: location
    appName: app.name
    cosmosAccountName: cosmosAccountName
    cosmosDatabaseName: app.name
    cosmosAutoscaleMaxThroughput: cosmosAutoscaleMaxThroughput
    cosmosMode: cosmosMode
    appInsightsId: appInsightsId
    containers: app.containers
    eventHubsNamespaceName: (app.?usesEventHubs ?? false) ? eventHubsNamespaceName : ''
    cosmosAppRoleId: cosmosAppRoleId
  }
}]

output identities array = [for (app, i) in apps: appInfra[i].outputs.identityPrincipalId]
output fluxVars array = [for (app, i) in apps: {
  name: app.name
  namespace: app.namespace
  identityClientId: appInfra[i].outputs.identityClientId
  identityId: appInfra[i].outputs.identityId
  identityPrincipalId: appInfra[i].outputs.identityPrincipalId
  usesOrleansClustering: app.?usesOrleansClustering ?? false
  cosmosDatabase: appInfra[i].outputs.databaseName
  cosmosContainer: app.cosmosContainer
  cosmosModelsContainer: app.?cosmosModelsContainer ?? ''
  eventHubEndpoint: (app.?usesEventHubs ?? false) ? eventHubEndpoint : ''
}]
