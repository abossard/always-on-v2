import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { buildAllPlatformsModelBicep, buildAppModelBicep, buildPlatformModelBicep } from './builder';
import * as signals from './signals';

type TestCase = {
  name: string;
  run: () => void;
};

const testCases: TestCase[] = [
  {
    name: 'declares capability-driven app permissions and per-stamp bindings',
    run: () => {
      const main = readFileSync(join(__dirname, '../../infra/main.bicep'), 'utf8');
      const stamp = readFileSync(join(__dirname, '../../infra/stamp.bicep'), 'utf8');
      const catalog = main.match(/param apps array = \[([\s\S]*?)\n\]/)?.[1];
      assert.ok(catalog);
      const entries = [...catalog.matchAll(/\{([^{}]*)\}/g)].map(match => match[1]);
      const capabilities = entries.map(entry => ({
        name: entry.match(/name: '([^']+)'/)?.[1],
        ai: /usesAI: true/.test(entry),
        queues: /usesQueues: true/.test(entry),
        events: /usesEventHubs: true/.test(entry),
        orleans: /usesOrleans: true/.test(entry),
      }));
      assert.deepEqual(capabilities, [
        { name: 'helloorleons', ai: false, queues: false, events: false, orleans: true },
        { name: 'darkux', ai: false, queues: false, events: false, orleans: false },
        { name: 'helloagents', ai: true, queues: true, events: false, orleans: true },
        { name: 'graphorleons', ai: false, queues: true, events: true, orleans: true },
      ]);
      for (let i = 0; i < entries.length; i++) {
        assert.match(entries[i], /usesOrleans: (true|false)/);
        assert.ok(main.includes(`{ usesAI: apps[${i}].?usesAI ?? false, principalId: appInfra[${i}].outputs.identityPrincipalId }`));
        assert.ok(main.includes(`usesQueues: apps[${i}].?usesQueues ?? false`));
        assert.ok(main.includes(`usesOrleans: apps[${i}].?usesOrleans ?? false`));
      }
      assert.match(main, /app => app\.usesAI\), app => app\.principalId/);
      assert.match(main, /empty\(ciServicePrincipalId\) \? \[\] : \[ciServicePrincipalId\]/);
      assert.match(main, /eventHubsNamespaceName: app\.\?usesEventHubs \?\? false/);
      assert.match(main, /storageAccountId: app\.\?usesQueues \?\? false \? resourceId\(stampRgName\(baseName, stamp\.regionKey, stamp\.stampKey\), 'Microsoft\.Storage\/storageAccounts', appQueueStorageName\(baseName, stamp\.regionKey, stamp\.stampKey, app\.name\)\)/);
      assert.match(main, /stampCosmosAccountId: app\.\?usesOrleans \?\? false \? stampLookup\[j\]\.outputs\.stampCosmosAccountId/);
      assert.match(stamp, /filter\(appFluxVars, app => app\.\?usesQueues \?\? false\)/);
      assert.match(stamp, /filter\(appFluxVars, app => app\.\?usesOrleans \?\? false\)/);
      assert.match(stamp, /scope: queueStorage\[i\]/);
      assert.match(stamp, /principalId: app\.identityPrincipalId/);
      assert.match(stamp, /targetResourceId: queueStorage\[i\]\.id/);
      assert.doesNotMatch(stamp, /queueStorage\[indexOf/);
      assert.match(stamp, /dependsOn: \[queueStorage\]/);
      for (const appName of ['helloagents', 'graphorleons']) {
        assert.ok(stamp.includes(`appQueueStorageName(baseName, regionKey, stampKey, '${appName}')}.queue.\${environment().suffixes.storage}/`));
      }
    },
  },
  {
    name: 'binds queue and Orleans dependencies to each declaring app stamp',
    run: () => {
      const app = buildAppModelBicep();
      const platform = buildPlatformModelBicep();
      assert.match(app, /resource queuesStampLeaf[\s\S]*?for \(stamp, i\) in stamps: if \(usesQueues\)[\s\S]*?azureResourceId: stamp\.storageAccountId/);
      assert.match(app, /resource rel_queues_leaf[\s\S]*?for \(stamp, i\) in stamps: if \(usesQueues\)[\s\S]*?childEntityName: queuesStampLeaf\[i\]\.name/);
      assert.match(app, /resource orleansStampLeaf[\s\S]*?for \(stamp, i\) in stamps: if \(usesOrleans\)[\s\S]*?azureResourceId: stamp\.stampCosmosAccountId[\s\S]*?azureMonitorWorkspaceResourceId: stamp\.amwResourceId/);
      assert.doesNotMatch(platform, /stampCosmosAccountId|eStampCosmos/);
    },
  },
  {
    name: 'uses stable CloudHealth API version in all generated modules',
    run: () => {
      const outputs = [
        buildPlatformModelBicep(),
        buildAllPlatformsModelBicep(),
        buildAppModelBicep(),
      ];
      for (const output of outputs) {
        assert.match(output, /@2026-11-01\b/);
        assert.doesNotMatch(output, /@2026-01-01-preview\b/);
      }
    },
  },
  {
    name: 'emits full dimensionFilter predicates and no legacy dimension field',
    run: () => {
      const dimensions = [
        { name: 'aksFailedPods', signal: signals.aksFailedPods(), expectedFilter: "phase eq 'Failed'" },
        { name: 'fdRequestCount4xx', signal: signals.fdRequestCount4xx(), expectedFilter: "HttpStatusGroup eq '4XX'" },
        { name: 'cosmosClientErrors', signal: signals.cosmosClientErrors(), expectedFilter: "Status eq 'ClientOtherError'" },
        { name: 'cosmosThrottled', signal: signals.cosmosThrottled(), expectedFilter: "StatusCode eq '429'" },
        { name: 'queueTransactionErrors', signal: signals.queueTransactionErrors(), expectedFilter: "ResponseType eq 'ClientOtherError'" },
        { name: 'blobTransactionErrors', signal: signals.blobTransactionErrors(), expectedFilter: "ResponseType eq 'ClientOtherError'" },
        { name: 'cosmosServerErrors', signal: signals.cosmosServerErrors(), expectedFilter: "StatusCode eq '500'" },
      ];

      for (const dimension of dimensions) {
        assert.equal(dimension.signal.dimensionFilter, dimension.expectedFilter, dimension.name);
        assert.equal('dimension' in dimension.signal, false, `${dimension.name} still includes dimension`);
      }
    },
  },
  {
    name: 'defines AI capacity pressure from 429 ModelRequests with strict thresholds',
    run: () => {
      const signal = signals.aiCapacityPressure();
      assert.equal(signal.metricNamespace, 'microsoft.cognitiveservices/accounts');
      assert.equal(signal.metricName, 'ModelRequests');
      assert.equal(signal.timeGrain, 'PT5M');
      assert.equal(signal.aggregationType, 'Total');
      assert.equal(signal.dimensionFilter, "StatusCode eq '429'");
      assert.equal(signal.threshold.direction, 'higher-is-worse');
      assert.equal(signal.threshold.degraded, 0);
      assert.equal(signal.threshold.unhealthy, 10);
    },
  },
  {
    name: 'labels AI latency as service first response, not end-to-end client latency',
    run: () => {
      const signal = signals.aiLatency();
      assert.equal(signal.metricName, 'AzureOpenAITimeToResponse');
      assert.equal(signal.displayName, 'AI Service First Response Latency');
    },
  },
  {
    name: 'builds and validates Front Door origin filter with normalized port and escaping',
    run: () => {
      assert.equal(signals.fdOriginLatency('darkux-eastus2-001.eastus2.alwayson.actor').dimensionFilter, "Origin eq 'darkux-eastus2-001.eastus2.alwayson.actor:443'");
      assert.equal(signals.fdOriginLatency('darkux-eastus2-001.eastus2.alwayson.actor:443').dimensionFilter, "Origin eq 'darkux-eastus2-001.eastus2.alwayson.actor:443'");
      assert.equal(signals.fdOriginLatency("edge'o").dimensionFilter, "Origin eq 'edge''o:443'");
      assert.equal(signals.fdOriginLatency("edge'o:443").dimensionFilter, "Origin eq 'edge''o:443'");
      assert.equal(signals.fdOriginLatency('a'.repeat(253)).dimensionFilter, `Origin eq '${'a'.repeat(253)}:443'`);
      assert.throws(() => signals.fdOriginLatency(''), /between 1 and 253/);
      assert.throws(() => signals.fdOriginLatency('a'.repeat(254)), /between 1 and 253/);

      const app = buildAppModelBicep();
      assert.match(app, /endsWith\(toLower\(stamp\.originHostname\), ':443'\)/);
      assert.match(app, /format\('Origin eq \\'\{0\}\\''/);
      assert.match(app, /format\('Origin eq \\'\{0\}:443\\''/);
      assert.match(app, /replace\(stamp\.originHostname,/);
      assert.match(app, /@minLength\(1\)\s+@maxLength\(257\)\s+originHostname: string/);
      assert.match(app, /param stamps stampInput\[\]/);
    },
  },
  {
    name: 'preserves discovery addResourceHealthSignal as Disabled',
    run: () => {
      const allPlatforms = buildAllPlatformsModelBicep();
      assert.match(allPlatforms, /addResourceHealthSignal:\s*'Disabled'/);
    },
  },
  {
    name: 'groups platform leaves under Networking and Compute user flows',
    run: () => {
      const platform = buildPlatformModelBicep();

      for (const flowSeed of ['system-flow-networking', 'system-flow-compute']) {
        assert.match(platform, new RegExp(`guid\\(name, '${flowSeed}'\\)`));
      }

      for (const flowSymbol of ['eFlowNetworking', 'eFlowCompute']) {
        assert.match(platform, new RegExp(`resource ${flowSymbol} 'Microsoft\\.CloudHealth/healthmodels/entities@2026-11-01'`));
      }

      const flowMemberships: Array<[string, string]> = [
        ['eFlowNetworking', 'eNetworking'],
        ['eFlowNetworking', 'eCerts'],
        ['eFlowCompute', 'eNodeCapacity'],
        ['eFlowCompute', 'eNodePressure'],
        ['eFlowCompute', 'eKubeSystem'],
        ['eFlowCompute', 'eAks'],
        ['eFlowCompute', 'eNodes'],
        ['eFlowCompute', 'eControlPlane'],
        ['eFlowCompute', 'eLifecycle'],
      ];

      for (const [parent, child] of flowMemberships) {
        assert.match(
          platform,
          new RegExp(`parentEntityName:\\s*${parent}\\.name[\\s\\S]*childEntityName:\\s*${child}\\.name`),
          `${parent} -> ${child}`,
        );
      }
    },
  },
  {
    name: 'removes em dash from generated healthmodel display strings',
    run: () => {
      const outputs = [
        buildPlatformModelBicep(),
        buildAllPlatformsModelBicep(),
        buildAppModelBicep(),
      ];
      for (const output of outputs) {
        const displayNameLines = output
          .split('\n')
          .filter(line => line.includes('displayName:'));
        for (const line of displayNameLines) {
          assert.doesNotMatch(line, /—/u);
        }
      }
    },
  },
];

let failures = 0;
for (const testCase of testCases) {
  try {
    testCase.run();
    console.log(`PASS: ${testCase.name}`);
  } catch (error) {
    failures += 1;
    console.error(`FAIL: ${testCase.name}`);
    console.error(error);
  }
}

if (failures > 0) {
  process.exit(1);
}
