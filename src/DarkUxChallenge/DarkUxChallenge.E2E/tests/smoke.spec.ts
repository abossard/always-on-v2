import { test, expect } from '@playwright/test';
import { dismissChallengeBriefing, enterLevel, startChallenge } from '../navigation';

test.describe('Smoke Tests', () => {
  test('welcome page loads and has start button', async ({ page }) => {
    await page.goto('/');
    await expect(page.getByTestId('start-challenge')).toBeVisible();
  });

  test('start challenge navigates to hub with level cards', async ({ page }) => {
    await startChallenge(page);
    await expect(page.getByTestId('level-card-1')).toBeVisible();
    await expect(page.getByTestId('level-card-2')).toBeVisible();
    await expect(page.getByTestId('level-card-3')).toBeVisible();
  });

  test('brand returns to the canonical hub from the hub and a level', async ({ page }) => {
    await startChallenge(page);
    const hubPath = new URL(page.url()).pathname;
    expect(hubPath).toMatch(/^\/[0-9a-f-]{36}$/);
    const brand = page.getByRole('link', { name: '🕵️ DarkUX Challenge' });

    await brand.click();
    await expect(page).toHaveURL((url) => url.pathname === hubPath);
    await expect(page.getByTestId('level-card-1')).toBeVisible();

    await enterLevel(page, 1);
    await brand.click();
    await expect(page).toHaveURL((url) => url.pathname === hubPath);
    await dismissChallengeBriefing(page);
    await expect(page.getByTestId('level-card-1')).toBeVisible();
  });

  test('API health endpoint responds', async ({ baseURL, request }) => {
    // In CI, the API is proxied through the SPA's Vite dev server
    const response = await request.get(`${baseURL}/api/users/00000000-0000-0000-0000-000000000000`);
    // 404 = API is reachable (user doesn't exist, but the endpoint works)
    expect(response.status()).toBe(404);
  });
});
