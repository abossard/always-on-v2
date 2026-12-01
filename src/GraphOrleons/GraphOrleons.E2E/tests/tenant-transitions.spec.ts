import { test, expect, type Page } from '@playwright/test';

interface TestStream extends EventTarget {
  url: string;
  closed: boolean;
  onerror: (() => void) | null;
}

declare global {
  interface Window {
    tenantStreams: TestStream[];
  }
}

test.beforeEach(async ({ page }) => {
  await page.route('**/api/tenants', route => route.fulfill({ json: ['ward-a', 'ward-b'] }));
  await page.addInitScript(() => {
    window.tenantStreams = [];
    window.EventSource = class extends EventTarget {
      closed = false;
      onerror = null;
      constructor(public url: string) {
        super();
        window.tenantStreams.push(this);
      }
      close() { this.closed = true; }
    } as unknown as typeof EventSource;
  });
  await page.clock.install({ time: new Date('2026-01-01T00:00:00Z') });
  await page.clock.pauseAt(new Date('2026-01-01T00:00:01Z'));
  await page.goto('/');
  await expect(page.getByTestId('tenant-selector').locator('option')).toHaveCount(3);
});

async function selectTenant(page: Page, tenant: string) {
  await page.getByTestId('tenant-selector').selectOption(tenant);
  await page.waitForFunction(tenant => window.tenantStreams.some(
    stream => stream.url.includes(`/tenants/${tenant}/`) && !stream.closed,
  ), tenant);
  return page.evaluate(() => window.tenantStreams.length - 1);
}

async function emit(page: Page, stream: number, type: string, data: unknown = {}) {
  await page.evaluate(({ stream, type, data }) => {
    const source = window.tenantStreams[stream];
    if (type === 'error') source.onerror?.();
    else source.dispatchEvent(new MessageEvent(type, {
      data: typeof data === 'string' ? data : JSON.stringify(data),
    }));
  }, { stream, type, data });
}

async function showModel(page: Page, stream: number) {
  await emit(page, stream, 'model', { modelId: 'model', components: ['monitor'], edges: [] });
  await expect(page.getByTestId('current-model')).toBeVisible();
  await page.getByText('📋 List').click();
}

async function populateTenant(page: Page) {
  const stream = await selectTenant(page, 'ward-a');
  await showModel(page, stream);
  await emit(page, stream, 'component', {
    name: 'monitor',
    properties: [{ name: 'status', value: 'tenant-a-value', lastUpdated: '2026-01-01T00:00:00Z' }],
  });
  await emit(page, stream, 'origin', 'region-a');
  await emit(page, stream, 'ready');
  await expect(page.getByTestId('connection-status')).toContainText('Live (region-a)');
  await page.getByTestId('instrument-item').click();
  await expect(page.getByTestId('payload-panel')).toContainText('tenant-a-value');
  await expect(page.getByTestId('instrument-item')).toHaveClass(/bg-green-100/);
  return stream;
}

test('empty tenant clears the previous graph, payload, selection, flash and origin', async ({ page }) => {
  await populateTenant(page);
  const empty = await selectTenant(page, 'ward-b');

  await expect(page.getByTestId('connection-status')).toHaveText('○ Connecting…');
  await expect(page.getByTestId('connection-status')).not.toHaveAttribute('data-region');
  await expect(page.getByTestId('empty-model')).toBeVisible();
  await emit(page, empty, 'ready');
  await expect(page.getByTestId('connection-status')).toHaveText('● Live');
  await expect(page.getByTestId('current-model')).toHaveCount(0);
  await expect(page.getByTestId('payload-panel')).toHaveCount(0);
  await expect(page.getByTestId('payload-sender')).toHaveCount(0);
  await expect(page.getByTestId('current-model-id')).toHaveText('Model: —');
  await expect(page.getByTestId('graph-view')).not.toContainText('monitor');

  // Reusing a component name must not resurrect hidden tenant state.
  await showModel(page, empty);
  await expect(page.getByTestId('inline-props')).toHaveCount(0);
  await expect(page.getByTestId('payload-panel')).toHaveCount(0);
  await expect(page.getByTestId('instrument-item')).not.toHaveClass(/bg-green-100|bg-teal-50/);
  await expect(page.getByTestId('payload-component-select')).toHaveValue('');
  await expect(page.getByTestId('payload-value-input').first()).not.toHaveValue('tenant-a-value');

  await emit(page, empty, 'origin', 'region-b');
  await emit(page, empty, 'component', {
    name: 'monitor',
    properties: [{ name: 'status', value: 'tenant-b-value', lastUpdated: '2026-01-01T00:00:00Z' }],
  });
  await emit(page, empty, 'error');
  await expect(page.getByTestId('connection-status')).toHaveText('○ Connecting…');
  await emit(page, empty, 'ready');
  await expect(page.getByTestId('connection-status')).toHaveText('● Live (region-b)');
  await page.getByTestId('instrument-item').click();
  await expect(page.getByTestId('payload-panel')).toContainText('tenant-b-value');
  await expect(page.getByTestId('payload-panel')).not.toContainText('tenant-a-value');
});

test('empty tenant ignores closed stream callbacks, including after reselecting a tenant', async ({ page }) => {
  const old = await populateTenant(page);

  for (const tenant of ['ward-b', '', 'ward-a']) {
    let current: number | undefined;
    if (tenant) current = await selectTenant(page, tenant);
    else await page.getByTestId('tenant-selector').selectOption('');
    expect(await page.evaluate(old => window.tenantStreams[old].closed, old)).toBe(true);

    await emit(page, old, 'origin', 'stale-region');
    await emit(page, old, 'model', { modelId: 'stale-model', components: ['stale-node'], edges: [] });
    await emit(page, old, 'component', { name: 'monitor', properties: [{ name: 'stale', value: 'stale' }] });
    await emit(page, old, 'ready');
    await expect(page.getByTestId(tenant ? 'empty-model' : 'empty-state')).toBeVisible();
    await expect(page.getByTestId('current-model')).toHaveCount(0);

    if (current !== undefined) {
      await expect(page.getByTestId('connection-status')).toHaveText('○ Connecting…');
      await emit(page, current, 'ready');
      await emit(page, old, 'error');
      await expect(page.getByTestId('connection-status')).toHaveText('● Live');
      await expect(page.getByTestId('connection-status')).not.toHaveAttribute('data-region');
      await showModel(page, current);
      await expect(page.getByTestId('inline-props')).toHaveCount(0);
      await expect(page.getByTestId('instrument-item')).not.toHaveClass(/bg-green-100/);
    } else {
      await expect(page.getByTestId('connection-status')).toHaveCount(0);
    }
  }
});

test('empty tenant transition isolates old flash timers from matching component names', async ({ page }) => {
  await populateTenant(page);
  await page.clock.runFor(5000);
  const current = await selectTenant(page, 'ward-b');
  await showModel(page, current);
  await emit(page, current, 'component', { name: 'monitor', properties: [] });
  await expect(page.getByTestId('instrument-item')).toHaveClass(/bg-green-100/);

  await page.clock.runFor(5000);
  await expect(page.getByTestId('instrument-item')).toHaveClass(/bg-green-100/);
  await page.clock.runFor(5000);
  await expect(page.getByTestId('instrument-item')).not.toHaveClass(/bg-green-100/);
});
