import { useState, useEffect, useCallback } from 'react';
import { TenantSelector } from './components/TenantSelector';
import { GraphView } from './components/GraphView';
import { EventTools } from './components/EventTools';
import { PayloadSender } from './components/PayloadSender';
import { getTenants } from './api';
import type { GraphSnapshot, MergedProperty } from './types';

const BASE = '/api';

interface TenantViewState {
  selectedTenant: string | null;
  epoch: symbol;
  graph: GraphSnapshot;
  componentPayloads: Record<string, MergedProperty[]>;
  connected: boolean;
  originRegion: string | null;
  selectedNode: string | null;
  flashedComponents: Set<string>;
}

function createTenantView(selectedTenant: string | null): TenantViewState {
  return {
    selectedTenant,
    epoch: Symbol(),
    graph: { modelId: '', components: [], edges: [] },
    componentPayloads: {},
    connected: false,
    originRegion: null,
    selectedNode: null,
    flashedComponents: new Set(),
  };
}

export default function App() {
  const [tenants, setTenants] = useState<string[]>([]);
  const [view, setView] = useState(() => createTenantView(null));
  const { selectedTenant, epoch, graph, componentPayloads, connected, originRegion, selectedNode, flashedComponents } = view;

  const setSelectedTenant = useCallback((tenant: string | null) => {
    setView(prev => prev.selectedTenant === tenant ? prev : createTenantView(tenant));
  }, []);

  // Fetch tenants on mount + after sending events
  const refreshTenants = useCallback(async () => {
    const t = await getTenants();
    setTenants(t);
  }, []);

  useEffect(() => { refreshTenants(); }, [refreshTenants]);

  // SSE subscription — connect when tenant is selected, disconnect on deselect
  useEffect(() => {
    if (!selectedTenant) return;

    let active = true;
    const flashTimers = new Set<ReturnType<typeof setTimeout>>();
    const updateView = (update: (prev: TenantViewState) => TenantViewState) => {
      if (!active) return;
      setView(prev => active && prev.epoch === epoch ? update(prev) : prev);
    };

    const url = `${BASE}/tenants/${encodeURIComponent(selectedTenant)}/stream`;
    console.log(`[SSE] Subscribing to tenant "${selectedTenant}" → ${url}`);
    const es = new EventSource(url);

    es.addEventListener('origin', (e) => {
      if (e.data) updateView(prev => ({ ...prev, originRegion: e.data }));
    });

    es.addEventListener('model', (e) => {
      if (!active) return;
      const data = JSON.parse(e.data) as GraphSnapshot;
      console.log(`[SSE] model event: ${data.components.length} components, ${data.edges.length} edges`);
      updateView(prev => ({ ...prev, graph: data }));
    });

    es.addEventListener('component', (e) => {
      if (!active) return;
      const data = JSON.parse(e.data) as { name: string; properties: MergedProperty[] };
      if (data.name) {
        console.log(`[SSE] component event: "${data.name}" (${data.properties?.length ?? 0} props)`);
        updateView(prev => ({
          ...prev,
          componentPayloads: { ...prev.componentPayloads, [data.name]: data.properties ?? [] },
          flashedComponents: new Set(prev.flashedComponents).add(data.name),
        }));
        const timer = setTimeout(() => {
          flashTimers.delete(timer);
          updateView(prev => {
            const next = new Set(prev.flashedComponents);
            next.delete(data.name);
            return { ...prev, flashedComponents: next };
          });
        }, 10000);
        flashTimers.add(timer);
      }
    });

    es.addEventListener('ready', () => {
      console.log(`[SSE] Initial dump complete for "${selectedTenant}" — stream live`);
      updateView(prev => ({ ...prev, connected: true }));
    });

    es.onerror = () => {
      console.warn(`[SSE] Connection error for "${selectedTenant}"`);
      updateView(prev => ({ ...prev, connected: false }));
    };

    return () => {
      console.log(`[SSE] Unsubscribing from tenant "${selectedTenant}"`);
      active = false;
      es.close();
      flashTimers.forEach(clearTimeout);
    };
  }, [selectedTenant, epoch]);

  const handleSent = useCallback(() => {
    refreshTenants();
  }, [refreshTenants]);

  return (
    <div className="min-h-screen bg-gray-50 text-gray-800">
      <div className="mx-auto flex min-h-screen w-full flex-col gap-5 px-6 py-6" data-testid="app-container">
        {/* Header */}
        <header className="rounded-xl border border-teal-200 bg-white p-5 shadow-sm">
          <div className="flex items-center gap-3">
            <span className="text-3xl">🏥</span>
            <div>
              <h1 className="text-2xl font-bold text-teal-800">Hospital Instrument Monitor</h1>
              <p className="mt-0.5 text-sm text-gray-500">
                Real-time instrument telemetry via server-sent events (coool)
              </p>
            </div>
            {selectedTenant && (
              <span
                className={`ml-auto rounded-full px-2.5 py-1 text-xs font-medium ${
                  connected ? 'bg-green-100 text-green-700' : 'bg-amber-100 text-amber-700'
                }`}
                data-testid="connection-status"
                title={originRegion ? `Region: ${originRegion}` : undefined}
                data-region={originRegion ?? undefined}
              >
                {connected ? `● Live${originRegion ? ` (${originRegion})` : ''}` : '○ Connecting…'}
              </span>
            )}
          </div>
        </header>

        {/* Controls row */}
        <div className="grid gap-4 md:grid-cols-3">
          <div className="rounded-xl border border-gray-200 bg-white p-5 shadow-sm">
            <TenantSelector tenants={tenants} selected={selectedTenant} onSelect={setSelectedTenant} />
          </div>
          <div className="rounded-xl border border-gray-200 bg-white p-5 shadow-sm">
            <EventTools
              tenant={selectedTenant}
              components={graph.components}
              onSent={handleSent}
              onTenantUsed={(t) => { setSelectedTenant(t); }}
            />
          </div>
          <div className="rounded-xl border border-gray-200 bg-white p-5 shadow-sm">
            <PayloadSender
              key={selectedTenant}
              tenant={selectedTenant}
              components={graph.components}
              componentPayloads={componentPayloads}
              selectedNode={selectedNode}
              onSent={handleSent}
            />
          </div>
        </div>

        {/* Main content */}
        <main className="min-h-0 flex-1">
          <GraphView key={selectedTenant} graph={graph} selectedTenant={selectedTenant} componentPayloads={componentPayloads} flashedComponents={flashedComponents} selectedNode={selectedNode} onNodeSelect={node => setView(prev => ({ ...prev, selectedNode: node }))} />
        </main>
      </div>
    </div>
  );
}
