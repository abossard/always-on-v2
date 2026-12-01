const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const { test } = require('node:test');

const root = __dirname;
const template = JSON.parse(execFileSync('bicep', ['build', join(root, 'main.bicep'), '--stdout'], { encoding: 'utf8' }));
const apps = template.parameters.apps.defaultValue;

test('compiled infrastructure keeps each app and its module outputs in the same loop', () => {
  const catalog = template.resources.appCatalog.properties.template;
  const appInfra = catalog.resources.find(resource => resource.name.includes('deploy-app-'));
  const params = appInfra.properties.parameters;
  assert.match(params.appName.value, /parameters\('apps'\)\[copyIndex\(\)\]\.name/);
  assert.match(params.cosmosDatabaseName.value, /parameters\('apps'\)\[copyIndex\(\)\]\.name/);
  assert.match(params.containers.value, /parameters\('apps'\)\[copyIndex\(\)\]\.containers/);
  for (const field of ['identityClientId', 'identityId', 'identityPrincipalId', 'cosmosDatabase']) {
    assert.match(catalog.outputs.fluxVars.copy.input[field], /parameters\('apps'\)\[copyIndex\(\)\]\.name/);
  }
  for (const name of ['appRouting', 'appRoutingDefault']) {
    assert.match(template.resources[name].properties.parameters.appName.value, /parameters\('apps'\)\[copyIndex\(\)\]\.name/);
  }
  assert.match(template.outputs.appEndpoints.copy.input.frontDoorUrl, /appRouting\[\{0\}\].*copyIndex\(\)/);
  assert.match(template.outputs.appEndpoints.copy.input.frontDoorUrl, /appRoutingDefault\[\{0\}\].*copyIndex\(\)/);
  const fedCreds = template.resources.appStampFederatedCreds;
  assert.match(fedCreds.properties.parameters.oidcIssuerUrl.value, /stamps\[\{0\}\].*copyIndex\(\)/);
  const credentialModule = fedCreds.properties.template.resources.find(resource => resource.name.includes('fedcred'));
  assert.match(credentialModule.properties.parameters.serviceAccountName.value, /parameters\('apps'\)\[copyIndex\(\)\]\.name/);
  assert.match(credentialModule.properties.parameters.serviceAccountNamespace.value, /parameters\('apps'\)\[copyIndex\(\)\]\.namespace/);
  const stampResources = template.resources.stamps.properties.template.resources;
  assert.match(stampResources.helloAgentsStorageQueueRbac.properties.principalId, /variables\('helloAgentsApp'\).*identityPrincipalId/);
  assert.match(stampResources.graphOrleonsStorageQueueRbac.properties.principalId, /variables\('graphOrleonsApp'\).*identityPrincipalId/);
});

const stamp = readFileSync(join(root, 'stamp.bicep'), 'utf8');
const between = (start, end) => {
  const from = stamp.indexOf(start);
  const to = stamp.indexOf(end, from);
  assert.ok(from >= 0 && to > from, `Missing Bicep section: ${start}`);
  return stamp.slice(from, to);
};
const literal = value => {
  if (typeof value === 'string') return `'${value.replaceAll("'", "''")}'`;
  if (typeof value === 'boolean') return String(value);
  if (Array.isArray(value)) return `[${value.map(literal).join(', ')}]`;
  return `{ ${Object.entries(value).map(([key, item]) => `${key}: ${literal(item)}`).join(', ')} }`;
};

function evaluateStamp(appsToEvaluate) {
  const fixture = appsToEvaluate.map(app => ({
    name: app.name,
    namespace: `ns-${app.name}`,
    identityClientId: `client-${app.name}`,
    identityId: `identity-${app.name}`,
    identityPrincipalId: `principal-${app.name}`,
    usesOrleansClustering: app.usesOrleansClustering ?? false,
    cosmosDatabase: app.name,
    cosmosContainer: app.cosmosContainer,
    cosmosModelsContainer: app.cosmosModelsContainer ?? '',
    eventHubEndpoint: app.usesEventHubs ? 'events-endpoint' : '',
  }));
  const source = [
    `var appFluxVars = ${literal(fixture)}`,
    "var sharedFluxVars = {}",
    "var stampCosmos = { outputs: { orleansContainers: { helloorleonsCluster: 'hello-cluster', helloagentsCluster: 'agents-cluster', graphorleonsCluster: 'graph-cluster', graphorleonsPubsub: 'graph-pubsub' } } }",
    "var helloAgentsStorage = { properties: { primaryEndpoints: { queue: 'agents-queue' } } }",
    "var graphOrleonsStorage = { properties: { primaryEndpoints: { queue: 'graph-queue' } } }",
    "var helloOrleonsGatewayDnsLabel = 'hello'",
    "var darkuxGatewayDnsLabel = 'darkux'",
    "var helloAgentsGatewayDnsLabel = 'agents'",
    "var graphOrleonsGatewayDnsLabel = 'graph'",
    "var gatewayHostnameSuffix = 'example.invalid'",
    between('var appFluxByName =', "resource helloAgentsStorageQueueRbac"),
    between('var graphOrleonsIdentityId =', "resource graphOrleonsStorageQueueRbac"),
    between('var orleansPrincipalIds =', "module stampCosmos"),
    between('var commonAppFluxVars =', "resource fluxConfig"),
    'string({ flux: fluxSubstitute, agentsIdentity: helloAgentsIdentityId, graphIdentity: graphOrleonsIdentityId, principals: orleansPrincipalIds })',
    '',
  ].join('\n');
  const result = execFileSync('bicep', ['console'], { input: source, encoding: 'utf8' }).trim();
  return JSON.parse(result.slice(1, -1));
}

test('Flux substitutions and queue identities are invariant under catalog permutation', () => {
  const original = evaluateStamp(apps);
  original.principals.sort((a, b) => a.name.localeCompare(b.name));
  const permutations = values => values.length === 0
    ? [[]]
    : values.flatMap((value, i) => permutations(values.filter((_, j) => j !== i)).map(rest => [value, ...rest]));
  for (const permutation of permutations(apps)) {
    const actual = evaluateStamp(permutation);
    actual.principals.sort((a, b) => a.name.localeCompare(b.name));
    assert.deepEqual(actual, original, permutation.map(app => app.name).join(', '));
  }
  assert.equal(original.flux.HELLOAGENTS_NAMESPACE, 'ns-helloagents');
  assert.equal(original.flux.GRAPHORLEONS_COSMOS_MODELS_CONTAINER, 'graphorleons-models');
  assert.equal(original.agentsIdentity, 'identity-helloagents');
  assert.equal(original.graphIdentity, 'identity-graphorleons');
  assert.deepEqual(original.principals.map(app => app.name), ['graphorleons', 'helloagents', 'helloorleons']);
});

test('missing apps are guarded and new apps receive common Flux variables', () => {
  const extra = { name: 'newapp', cosmosContainer: 'newapp-data', usesOrleansClustering: true };
  const actual = evaluateStamp([extra, apps.find(app => app.name === 'darkux')]);
  assert.equal(actual.agentsIdentity, '');
  assert.equal(actual.graphIdentity, '');
  assert.equal(actual.flux.NEWAPP_COSMOS_CONTAINER, 'newapp-data');
  assert.equal(actual.flux.NEWAPP_IDENTITY_CLIENT_ID, 'client-newapp');
  assert.ok(!('HELLOAGENTS_NAMESPACE' in actual.flux));
  assert.deepEqual(actual.principals, [{ name: 'newapp', principalId: 'principal-newapp' }]);
});
