import { test, expect } from '@playwright/test';
import { resetAndStartElection, uiLogin } from './helpers.js';

const BUSY = 'The election is busy right now. Please try again in a moment.';
const busyResponse = {
  status: 503,
  contentType: 'application/json',
  headers: { 'Retry-After': '2' },
  body: JSON.stringify({ message: BUSY }),
};

test.describe('Busy election (lock timeout) responses', () => {
  test('the 503 busy message is shown for page loads and for actions', async ({ page }) => {
    await resetAndStartElection();
    await uiLogin(page, 's1.boy1@sue-test.local', 'StudentTest!123');
    await expect(page).toHaveURL(/\/nominate$/);

    // An action answered "busy": the toast shows the message.
    await page.route('**/api/Election/nominate', (route) => route.fulfill(busyResponse));
    await page.locator('button:has-text("Nominate myself")').first().click();
    await page.click('.modal button:has-text("Yes, nominate me")');
    await expect(page.getByText(BUSY)).toBeVisible();

    // A page load answered "busy": the page shows the message instead of failing silently.
    await page.route('**/api/Election/stage', (route) => route.fulfill(busyResponse));
    await page.reload();
    await expect(page.locator('.error', { hasText: BUSY })).toBeVisible();
  });
});
