import { test, expect } from '@playwright/test';
import { startChallenge } from '../navigation';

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

  test('API health endpoint responds', async ({ baseURL, request }) => {
    // In CI, the API is proxied through the SPA's Vite dev server
    const response = await request.get(`${baseURL}/api/users/00000000-0000-0000-0000-000000000000`);
    // 404 = API is reachable (user doesn't exist, but the endpoint works)
    expect(response.status()).toBe(404);
  });

  test('all hub decorations use the server solved outcome', async ({ page }) => {
    await page.route('**/api/users/*', async route => {
      const response = await route.fetch();
      const user = await response.json();
      user.completions = Array.from({ length: 13 }, (_, index) => ({
        level: index + 1,
        solved: index === 7,
        solvedByHuman: index === 7,
        solvedByAutomation: false,
        completedAt: new Date().toISOString(),
      }));
      await route.fulfill({ response, json: user });
    });
    await startChallenge(page);

    await expect(page.getByTestId('progress-count')).toHaveText('1/13');
    for (let level = 1; level <= 13; level++) {
      const card = page.getByTestId(`level-card-${level}`);
      const solved = level === 8;
      await expect(card).toHaveCSS('border-top-color', solved ? 'rgb(74, 222, 128)' : 'rgb(233, 69, 96)');
      await expect(page.getByTestId(`completion-${level}`)).toHaveCount(solved ? 1 : 0);
      await expect(page.getByTestId(`level-link-${level}`)).toContainText(solved ? 'Replay' : 'Start');
      if (solved) await expect(card).toContainText('✅');
      else await expect(card).not.toContainText('✅');
    }
  });
});
