import { test, expect } from '@playwright/test';
import { resetAndStartElection, uiLogin } from './helpers.js';

test.describe('Results page resilience', () => {
  test('a temporary results error keeps polling and recovers by itself', async ({ page }) => {
    await resetAndStartElection();
    await uiLogin(page, 's1.boy1@sue-test.local', 'StudentTest!123');

    // The first two results requests fail (initial load + first poll), then the API is healthy again.
    let calls = 0;
    await page.route('**/api/Election/results', async (route) => {
      calls += 1;
      if (calls <= 2) {
        await route.fulfill({
          status: 500,
          contentType: 'application/json',
          body: JSON.stringify({ message: 'Temporary results failure.' }),
        });
        return;
      }
      await route.continue();
    });

    await page.goto('/results');
    await expect(page.getByText('Temporary results failure.')).toBeVisible();

    // No click: the page polls on and replaces the error with the real (not yet announced) state.
    await expect(page.getByText('Results not announced yet')).toBeVisible({ timeout: 15_000 });
    await expect(page.getByText('Temporary results failure.')).toHaveCount(0);
    expect(calls).toBeGreaterThanOrEqual(3);
  });
});
