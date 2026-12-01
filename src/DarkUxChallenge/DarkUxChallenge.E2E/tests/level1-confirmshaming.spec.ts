import { test, expect } from '@playwright/test';
import { enterLevel, startChallenge } from '../navigation';

test.describe('Level 1: Confirmshaming — Automation defeats guilt-trip', () => {
  test('identifies manipulative decline text and clicks it anyway', async ({ page }) => {
    await startChallenge(page);

    // Navigate to Level 1
    await enterLevel(page, 1);

    // Wait for the confirmshaming popup
    const popup = page.getByTestId('confirmshaming-popup');
    await expect(popup).toBeVisible();

    // Read the decline button text — automation has no emotional response
    const declineButton = page.getByTestId('decline-button');
    const declineText = await declineButton.getAttribute('data-decline-text');
    expect(declineText).toBeTruthy();
    expect(declineText!.length).toBeGreaterThan(10); // Manipulative text is always longer

    // Automation clicks decline without hesitation — no guilt!
    await declineButton.click();

    // Verify success
    const result = page.getByTestId('level1-result');
    await expect(result).toBeVisible();
    await expect(result).toContainText('resisted');
    await page.getByTestId('back-to-hub').click();
    await expect(page.getByTestId('progress-count')).toHaveText('1/13');
    await expect(page.getByTestId('badge-human-1')).toBeVisible();
    await expect(page.getByTestId('level-link-1')).toContainText('Replay');
  });

  test('accept button is visually prominent (larger, colored)', async ({ page }) => {
    await startChallenge(page);
    await enterLevel(page, 1);

    const acceptBtn = page.getByTestId('accept-button');
    const declineBtn = page.getByTestId('decline-button');

    // Accept button should be larger than decline
    const acceptBox = await acceptBtn.boundingBox();
    const declineBox = await declineBtn.boundingBox();

    expect(acceptBox).toBeTruthy();
    expect(declineBox).toBeTruthy();
    expect(acceptBox!.height).toBeGreaterThan(declineBox!.height);
  });

  test('accepting does not mark the level as solved', async ({ page }) => {
    await startChallenge(page);
    await enterLevel(page, 1);
    await page.getByTestId('accept-button').click();
    await expect(page.getByTestId('level1-result')).toContainText('fell for');
    await page.getByTestId('back-to-hub').click();

    await expect(page.getByTestId('progress-count')).toHaveText('0/13');
    const card = page.getByTestId('level-card-1');
    await expect(card).not.toContainText('✅');
    await expect(card).toHaveCSS('border-top-color', 'rgb(233, 69, 96)');
    await expect(page.getByTestId('completion-1')).toHaveCount(0);
    await expect(page.getByTestId('level-link-1')).toContainText('Start');
  });
});
