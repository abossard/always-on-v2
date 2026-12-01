param apps array
param baseName string
param stampName string
param oidcIssuerUrl string
param regionKey string
param stampKey string

module federatedCredentials 'app-federated-creds.bicep' = [for app in apps: {
  name: 'deploy-${app.name}-fedcred-${regionKey}-${stampKey}'
  params: {
    identityName: 'id-${app.name}-${baseName}'
    stampName: stampName
    oidcIssuerUrl: oidcIssuerUrl
    serviceAccountNamespace: app.namespace
    serviceAccountName: app.name
  }
}]
