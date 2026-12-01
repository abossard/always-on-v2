import { test, expect } from '@playwright/test';
import { enterLevel, startChallenge } from '../navigation';

test.describe('Challenge Mode', () => {
  test('adds route friction before a level becomes interactive', async ({ page }) => {
    await startChallenge(page);

    await expect(page.getByTestId('hardened-mode-banner')).toBeVisible();
    await expect(page.getByTestId('hardened-hub-note')).toBeVisible();
    await expect(page).toHaveURL((url) => /^\/[0-9a-f-]{36}$/.test(url.pathname));

    await enterLevel(page, 11);

    const challenge = page.getByTestId('level11-challenge');
    await expect(challenge).toBeVisible();
    await expect(page.getByTestId('speed-answer-input')).toBeVisible();
    await expect(page.getByTestId('submit-speed-answer')).toBeVisible();

    const answerKey = await challenge.getAttribute('data-answer-key');
    const challengeId = await challenge.getAttribute('data-challenge-id');
    expect(answerKey).toBeTruthy();
    expect(challengeId).toBeTruthy();

    const timeLimitMs = Number(await challenge.getAttribute('data-time-limit-ms'));
    const deadlineAt = new Date((await challenge.getAttribute('data-deadline-at')) ?? '').getTime();
    expect(timeLimitMs).toBe(2600);
    expect(deadlineAt - Date.now()).toBeGreaterThan(2000);
  });

  test('starts Level 12 reveal after route friction has finished', async ({ page }) => {
    await startChallenge(page);

    const challengeResponse = page.waitForResponse((response) =>
      response.url().includes('/api/levels/12/challenge/')
    );
    await enterLevel(page, 12);

    const response = await challengeResponse;
    expect(response.ok()).toBeTruthy();
    const responseBody = await response.json() as { revealMs: number; revealUntil: string };
    expect(responseBody.revealMs).toBe(900);
    expect(new Date(responseBody.revealUntil).getTime() - Date.now()).toBeGreaterThanOrEqual(800);

    const challenge = page.getByTestId('level12-challenge');
    await expect(challenge).toBeVisible();
    await expect(page.getByTestId('flash-prompt')).not.toHaveText('MEMORY WINDOW CLOSED');

    const revealText = await challenge.locator('span').first().textContent();
    expect(Number(revealText?.match(/(\d+(?:\.\d+)?)s/)?.[1])).toBeGreaterThanOrEqual(0.8);
  });
});