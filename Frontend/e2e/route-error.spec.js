import { test, expect } from '@playwright/test';
import { resetAndStartElection, uiLogin } from './helpers.js';

const LOAD_FAILED = 'This page could not be loaded';

test.describe('Lazy route load failures', () => {
  test('a failed page import shows a friendly error with Reload instead of a blank app', async ({ page }) => {
    await resetAndStartElection();
    await uiLogin(page, 's1.boy1@sue-test.local', 'StudentTest!123');

    // The Results page chunk fails to download (dev server: /src/pages/WinnersPage.jsx, build: a hashed chunk).
    await page.route(/\/(src\/pages\/WinnersPage\.jsx|assets\/WinnersPage-[^/]*\.js)(\?.*)?$/, (route) => route.abort());
    await page.goto('/results');

    const alert = page.getByRole('alert');
    await expect(alert).toContainText(LOAD_FAILED);
    await expect(page.locator('header').first()).toBeVisible();   // the app shell is still there
    const reload = alert.getByRole('button', { name: 'Reload' });
    await expect(reload).toBeVisible();

    // Once the network is back, Reload recovers.
    await page.unrouteAll({ behavior: 'ignoreErrors' });
    await reload.click();
    await expect(page.locator('h1').first()).toContainText('Results');
    await expect(page.getByRole('alert')).toHaveCount(0);
  });

  test('a failed admin page import keeps the admin sidebar usable', async ({ page }) => {
    await resetAndStartElection();
    await page.setViewportSize({ width: 1280, height: 900 });
    await uiLogin(page, 'teacher.s1@sue-test.local', 'TeacherTest!123');
    await expect(page).toHaveURL(/\/admin\/class\/1$/);

    await page.route(/\/(src\/pages\/AdminCommittees\.jsx|assets\/AdminCommittees-[^/]*\.js)(\?.*)?$/, (route) => route.abort());
    await page.locator('aside a[href="/admin/committees"]').click();

    const alert = page.locator('main').getByRole('alert');
    await expect(alert).toContainText(LOAD_FAILED);
    await expect(page.locator('aside')).toBeVisible();

    // Navigating to another page clears the error.
    await page.locator('aside a[href="/admin/class/1"]').click();
    await expect(page.getByRole('alert')).toHaveCount(0);
    await expect(page).toHaveURL(/\/admin\/class\/1$/);
  });
});
