import { test, expect } from '@playwright/test';
import {
  apiRequest,
  apiLogin,
  resetAndStartElection,
  uiLogin,
  uiLogout,
} from './helpers.js';

const WIDTHS = [375, 768, 1024, 1280];

async function checkRoutesAtAllWidths(page, routes) {
  const consoleErrors = [];
  const pageErrors = [];
  const onConsole = (msg) => {
    if (msg.type() === 'error') consoleErrors.push(`${page.url()}: ${msg.text()}`);
  };
  const onPageError = (err) => pageErrors.push(`${page.url()}: ${String(err)}`);
  page.on('console', onConsole);
  page.on('pageerror', onPageError);

  try {
    const overflows = [];
    for (const width of WIDTHS) {
      await page.setViewportSize({ width, height: 844 });
      for (const route of routes) {
        await page.goto(route, { waitUntil: 'domcontentloaded' });
        // Wait for initial loading indicators and skeletons to clear so populated cards/tables are measured
        await page.waitForFunction(
          () => {
            if (document.querySelector('.skeleton')) return false;
            const text = document.body?.innerText || '';
            return !/^Loading(\.\.\.| dashboard\.\.\.| winners\.\.\.)?$/i.test(text.trim());
          },
          { timeout: 10000 },
        );
        await page.waitForTimeout(200);

        const metrics = await page.evaluate(() => ({
          scrollWidth: document.documentElement.scrollWidth,
          innerWidth: window.innerWidth,
        }));
        if (metrics.scrollWidth > metrics.innerWidth) {
          overflows.push(`${route} @ ${width}px: scrollWidth=${metrics.scrollWidth} > innerWidth=${metrics.innerWidth}`);
        }
      }
    }

    expect(overflows, 'No horizontal overflow at 375/768/1024/1280px').toEqual([]);
    expect(consoleErrors, 'No console errors across responsive check').toEqual([]);
    expect(pageErrors, 'No uncaught page errors across responsive check').toEqual([]);
  } finally {
    page.off('console', onConsole);
    page.off('pageerror', onPageError);
  }
}

test.describe('Responsive layout and zero console errors', () => {
  test.beforeAll(async () => {
    await resetAndStartElection();
    // Nominate s1.boy1 for committee 101 so /my-competitors returns 200 with populated data
    const studentToken = await apiLogin('s1.boy1@sue-test.local', 'StudentTest!123');
    const nom = await apiRequest('POST', '/Election/nominate', studentToken, { committeeId: 101 });
    if (nom.status !== 200) {
      throw new Error(`Failed to nominate s1.boy1 in responsive setup: HTTP ${nom.status} ${nom.text}`);
    }
  });

  test('unauthenticated login page has no overflow or console errors at 375/768/1024/1280', async ({ page }) => {
    await checkRoutesAtAllWidths(page, ['/login']);
  });

  test('SuperAdmin pages have no overflow or console errors at 375/768/1024/1280', async ({ page }) => {
    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await checkRoutesAtAllWidths(page, [
      '/admin',
      '/admin/classes',
      '/admin/committees',
      '/admin/winners',
      '/admin/school-round',
      '/admin/users',
      '/admin/class/1',
    ]);
    await uiLogout(page);
  });

  test('Teacher pages have no overflow or console errors at 375/768/1024/1280', async ({ page }) => {
    await uiLogin(page, 'teacher.s1@sue-test.local', 'TeacherTest!123');
    await checkRoutesAtAllWidths(page, [
      '/admin/class/1',
      '/admin',
      '/admin/committees',
      '/admin/winners',
      '/admin/school-round',
    ]);
    await uiLogout(page);
  });

  test('Student pages have no overflow or console errors at 375/768/1024/1280', async ({ page }) => {
    await uiLogin(page, 's1.boy1@sue-test.local', 'StudentTest!123');
    await checkRoutesAtAllWidths(page, [
      '/nominate',
      '/vote',
      '/my-competitors',
      '/results',
      '/school-round',
    ]);
    await uiLogout(page);
  });
});
