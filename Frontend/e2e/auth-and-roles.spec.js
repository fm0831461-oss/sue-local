import { test, expect } from '@playwright/test';
import { refreshDateFixtures, uiLogin, uiLogout } from './helpers.js';

test.describe('Authentication and role boundaries', () => {
  test('rejects invalid, absent, inactive, and misconfigured accounts with clear messages', async ({ page }) => {
    refreshDateFixtures();
    await uiLogin(page, 's1.boy4@sue-test.local', 'WrongPass!', false);
    await expect(page.locator('.error-toast')).toContainText('Invalid email or password');

    await uiLogin(page, 's1.absent@sue-test.local', 'StudentTest!123', false);
    await expect(page.locator('.error-toast')).toContainText(/absent/i);

    await uiLogin(page, 's1.inactive@sue-test.local', 'StudentTest!123', false);
    await expect(page.locator('.error-toast')).toContainText('Invalid email or password');

    await uiLogin(page, 'teacher.plain@sue-test.local', 'TeacherTest!123', false);
    await expect(page.locator('.error-toast')).toContainText('Invalid email or password');

    await uiLogin(page, 'teacher.unassigned@sue-test.local', 'TeacherTest!123', false);
    await expect(page.locator('.error-toast')).toContainText(/not assigned/i);

    await uiLogin(page, 'teacher.multi@sue-test.local', 'TeacherTest!123', false);
    await expect(page.locator('.error-toast')).toContainText(/multiple/i);
  });

  test('routes each role to its home page and enforces cross-role and cross-class guards', async ({ page }) => {
    const consoleErrors = [];
    page.on('console', (msg) => {
      if (msg.type() === 'error' || msg.text().includes('Rules of Hooks')) {
        consoleErrors.push(msg.text());
      }
    });

    // Student lands on /nominate and cannot open /admin
    await uiLogin(page, 's1.boy1@sue-test.local', 'StudentTest!123');
    await expect(page).toHaveURL(/\/nominate$/);
    await page.goto('/admin');
    await expect(page).toHaveURL(/\/login$/);

    // Teacher S1 lands on /admin/class/1 and is redirected back if visiting /admin/class/2
    await uiLogin(page, 'teacher.s1@sue-test.local', 'TeacherTest!123');
    await expect(page).toHaveURL(/\/admin\/class\/1$/);
    await expect(page.locator('h1')).toContainText('S1');
    await page.goto('/admin/class/2');
    await expect(page).toHaveURL(/\/admin\/class\/1$/);
    await expect(page.locator('h1')).toContainText('S1');
    await uiLogout(page);

    // SuperAdmin lands on /admin with accurate sidebar scope
    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await expect(page).toHaveURL(/\/admin$/);
    await expect(page.locator('.admin-scope')).toContainText('School round & election admin');
    await expect(page.locator('.admin-scope')).not.toContainText('Read-only access to everything');

    // Collapsing sidebar survives logout while auth keys are removed
    await page.click('button.sidebar-collapse-btn');
    await uiLogout(page);
    const storage = await page.evaluate(() => ({
      sidebar: localStorage.getItem('sidebar_collapsed'),
      token: localStorage.getItem('token'),
      role: localStorage.getItem('role'),
    }));
    expect(storage.sidebar).toBe('1');
    expect(storage.token).toBeNull();
    expect(storage.role).toBeNull();

    expect(consoleErrors).toEqual([]);
  });
});
