import { test, expect } from '@playwright/test';
import { enterLevel, startChallenge } from '../navigation';

test.describe('Level 5: Preselection — Automation detects and unchecks all pre-selected options', () => {
  test('detects all pre-selected toggles and unchecks them', async ({ page }) => {
    await startChallenge(page);
    await enterLevel(page, 5);

    // Wait for settings to load
    const saveBtn = page.getByTestId('save-settings');
    await expect(saveBtn).toBeVisible();

    // Verify all settings start with data-default-value="true" (pre-selected)
    const settings = page.locator('[data-testid^="setting-"]');
    const count = await settings.count();
    expect(count).toBeGreaterThan(0);

    for (let i = 0; i < count; i++) {
      const setting = settings.nth(i);
      const defaultValue = await setting.getAttribute('data-default-value');
      expect(defaultValue).toBe('true');
    }

    // Uncheck all toggles — automation detects the dark pattern
    const toggles = [
      'toggle-newsletterOptIn',
      'toggle-shareDataWithPartners',
      'toggle-locationTracking',
      'toggle-pushNotifications',
    ];

    for (const toggleId of toggles) {
      await page.getByTestId(toggleId).click();
    }

    // Submit with all unchecked
    await saveBtn.click();

    // Verify completion
    const result = page.getByTestId('level5-result');
    await expect(result).toBeVisible();
    await expect(result).toContainText('unchecked all the sneaky defaults');
  });

  test('partial API update does not mark the level as solved', async ({ page }) => {
    await startChallenge(page);
    const userId = new URL(page.url()).pathname.slice(1);
    const response = await page.request.post(`/api/levels/5/settings/${userId}`, {
      data: { newsletterOptIn: false },
    });
    expect(response.ok()).toBeTruthy();
    expect(await response.json()).toMatchObject({ changedFromDefaults: 1, solved: false });
    await page.reload();

    await expect(page.getByTestId('progress-count')).toHaveText('0/13');
    const card = page.getByTestId('level-card-5');
    await expect(card).not.toContainText('✅');
    await expect(card).toHaveCSS('border-top-color', 'rgb(233, 69, 96)');
    await expect(page.getByTestId('completion-5')).toHaveCount(0);
    await expect(page.getByTestId('level-link-5')).toContainText('Start');
  });
});
