import { test, expect } from '@playwright/test';
import {
  apiLogin,
  apiRequest,
  resetAndStartElection,
  uiLogin,
  uiLogout,
} from './helpers.js';

test.describe('UI/UX, accessibility, mobile navigation, toasts, and reduced motion', () => {
  test.beforeEach(async () => {
    await resetAndStartElection();
  });

  test('mobile drawer opens, manages focus, enforces 44px touch targets, and closes on Escape', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 844 });
    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await expect(page).toHaveURL(/\/admin$/);

    const burger = page.locator('.admin-mobilebar .burger');
    const sidebar = page.locator('#admin-sidebar');
    await expect(burger).toBeVisible();
    await expect(burger).toHaveAttribute('aria-expanded', 'false');
    await expect(burger).toHaveAttribute('aria-controls', 'admin-sidebar');

    const burgerBox = await burger.boundingBox();
    expect(burgerBox.width).toBeGreaterThanOrEqual(44);
    expect(burgerBox.height).toBeGreaterThanOrEqual(44);

    await burger.click();
    await expect(burger).toHaveAttribute('aria-expanded', 'true');
    await expect(sidebar).toHaveClass(/\bopen\b/);
    await expect(page.locator('.admin-backdrop')).toBeVisible();

    const closeBtn = page.locator('.drawer-close-btn');
    await expect(closeBtn).toBeVisible();
    await expect(closeBtn).toHaveAttribute('aria-label', 'Close navigation menu');
    const closeBox = await closeBtn.boundingBox();
    expect(closeBox.width).toBeGreaterThanOrEqual(44);
    expect(closeBox.height).toBeGreaterThanOrEqual(44);

    const logoutBtn = page.locator('.admin-logout');
    await expect(logoutBtn).toHaveAttribute('aria-label', 'Log out');
    const logoutBox = await logoutBtn.boundingBox();
    expect(logoutBox.width).toBeGreaterThanOrEqual(44);
    expect(logoutBox.height).toBeGreaterThanOrEqual(44);

    const focusInsideDrawer = await page.evaluate(() => {
      const aside = document.getElementById('admin-sidebar');
      return Boolean(aside && aside.contains(document.activeElement));
    });
    expect(focusInsideDrawer).toBe(true);

    await page.keyboard.press('Escape');
    await expect(sidebar).not.toHaveClass(/\bopen\b/);
    await expect(burger).toHaveAttribute('aria-expanded', 'false');

    const focusReturnedToBurger = await page.evaluate(() => (
      document.activeElement?.classList.contains('burger') ?? false
    ));
    expect(focusReturnedToBurger).toBe(true);

    // Reopen drawer so the mobile logout button is clickable on screen
    await burger.click();
    await expect(sidebar).toHaveClass(/\bopen\b/);
    await uiLogout(page);
  });

  test('closed mobile drawer is inert and out of the tab order; open drawer traps Tab; desktop sidebar unchanged', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 844 });
    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await expect(page).toHaveURL(/\/admin$/);

    const sidebar = page.locator('#admin-sidebar');
    const burger = page.locator('.admin-mobilebar .burger');
    const focusInDrawer = () => page.evaluate(() => {
      const aside = document.getElementById('admin-sidebar');
      return Boolean(aside && aside.contains(document.activeElement));
    });

    // Closed: inert + aria-hidden, and tabbing through the page never lands inside the drawer.
    await expect(sidebar).toHaveAttribute('inert', '');
    await expect(sidebar).toHaveAttribute('aria-hidden', 'true');
    await page.locator('body').click({ position: { x: 5, y: 300 } });
    for (let i = 0; i < 25; i++) {
      await page.keyboard.press('Tab');
      expect(await focusInDrawer()).toBe(false);
    }

    // Open: interactive, focus moves in and Tab / Shift+Tab stay inside.
    await burger.click();
    await expect(sidebar).toHaveClass(/\bopen\b/);
    await expect(sidebar).not.toHaveAttribute('inert', /.*/);
    await expect(sidebar).not.toHaveAttribute('aria-hidden', /.*/);
    await expect.poll(focusInDrawer).toBe(true);
    for (let i = 0; i < 20; i++) {
      await page.keyboard.press('Tab');
      expect(await focusInDrawer()).toBe(true);
    }
    for (let i = 0; i < 5; i++) {
      await page.keyboard.press('Shift+Tab');
      expect(await focusInDrawer()).toBe(true);
    }

    // Closed again: inert again, focus back on the burger.
    await page.keyboard.press('Escape');
    await expect(sidebar).toHaveAttribute('inert', '');
    await expect(burger).toBeFocused();

    // Desktop: the sidebar is a normal, focusable navigation.
    await page.setViewportSize({ width: 1280, height: 900 });
    await expect(sidebar).not.toHaveAttribute('inert', /.*/);
    await expect(sidebar).not.toHaveAttribute('aria-hidden', /.*/);
    await page.locator('aside a[href="/admin/committees"]').focus();
    expect(await focusInDrawer()).toBe(true);
  });

  test('an open mobile drawer closes when the window grows past the breakpoint: no Tab trap or scroll lock on desktop', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 844 });
    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await expect(page).toHaveURL(/\/admin$/);

    const sidebar = page.locator('#admin-sidebar');
    const burger = page.locator('.admin-mobilebar .burger');
    await burger.click();
    await expect(sidebar).toHaveClass(/\bopen\b/);
    await expect.poll(() => page.evaluate(() => document.body.style.overflow)).toBe('hidden');

    // Grow to desktop while the drawer is open.
    await page.setViewportSize({ width: 1280, height: 900 });
    await expect(burger).toHaveAttribute('aria-expanded', 'false');
    await expect(sidebar).not.toHaveClass(/\bopen\b/);
    await expect(page.locator('.admin-backdrop')).toHaveCount(0);
    await expect.poll(() => page.evaluate(() => document.body.style.overflow)).not.toBe('hidden');
    await expect(sidebar).not.toHaveAttribute('inert', /.*/);

    // Tab leaves the sidebar and reaches the main content.
    await page.locator('aside a[href="/admin/committees"]').focus();
    const focusInMain = () => page.evaluate(() => Boolean(document.querySelector('main.admin-main')?.contains(document.activeElement)));
    let reachedMain = false;
    for (let i = 0; i < 40 && !reachedMain; i++) {
      await page.keyboard.press('Tab');
      reachedMain = await focusInMain();
    }
    expect(reachedMain).toBe(true);

    // Shrinking again shows a closed drawer.
    await page.setViewportSize({ width: 375, height: 844 });
    await expect(sidebar).toHaveAttribute('inert', '');
    await expect(sidebar).not.toHaveClass(/\bopen\b/);
    await expect(burger).toHaveAttribute('aria-expanded', 'false');
  });

  test('student compact mobile menu toggles cleanly and closes on Escape at 375px', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 844 });
    await uiLogin(page, 's1.boy1@sue-test.local', 'StudentTest!123');

    const menuBtn = page.locator('.topbar-menu-btn');
    const menu = page.locator('#student-nav');
    await expect(menuBtn).toBeVisible();
    await expect(menuBtn).toHaveAttribute('aria-expanded', 'false');
    await expect(menuBtn).toHaveAttribute('aria-controls', 'student-nav');

    const btnBox = await menuBtn.boundingBox();
    expect(btnBox.width).toBeGreaterThanOrEqual(44);
    expect(btnBox.height).toBeGreaterThanOrEqual(44);

    await menuBtn.click();
    await expect(menuBtn).toHaveAttribute('aria-expanded', 'true');
    await expect(menu).toHaveClass(/\bopen\b/);

    const overflow = await page.evaluate(() => (
      document.documentElement.scrollWidth > window.innerWidth
    ));
    expect(overflow).toBe(false);

    await page.keyboard.press('Escape');
    await expect(menu).not.toHaveClass(/\bopen\b/);
    await expect(menuBtn).toHaveAttribute('aria-expanded', 'false');

    await menuBtn.click();
    await expect(menu).toHaveClass(/\bopen\b/);
    await uiLogout(page);
  });

  test('toasts appear for user actions and can be dismissed', async ({ page }) => {
    // Nominate one student so class 1 can open voting and extend timer
    const studentToken = await apiLogin('s1.boy1@sue-test.local', 'StudentTest!123');
    const nom = await apiRequest('POST', '/Election/nominate', studentToken, { committeeId: 101 });
    expect(nom.status).toBe(200);

    await page.setViewportSize({ width: 1280, height: 844 });
    await uiLogin(page, 'teacher.s1@sue-test.local', 'TeacherTest!123');
    await page.goto('/admin/class/1');

    const openVotingBtn = page.getByRole('button', { name: /Open Voting/i });
    await expect(openVotingBtn).toBeEnabled();
    await openVotingBtn.click();

    const firstToast = page.locator('.toast-viewport .toast').first();
    await expect(firstToast).toBeVisible();
    await expect(firstToast).toHaveAttribute('role', 'status');

    const extendBtn = page.getByRole('button', { name: '+10 min' });
    await expect(extendBtn).toBeEnabled();
    await extendBtn.click();

    const extendToast = page.locator('.toast-viewport .toast', { hasText: 'Timer extended by 10 minutes.' });
    await expect(extendToast).toBeVisible();
    await extendToast.locator('.toast-close').click();
    await expect(extendToast).toBeHidden();

    await uiLogout(page);
  });

  test('ConfirmDialog traps Tab focus inside modal and returns focus on Escape', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 844 });
    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await expect(page).toHaveURL(/\/admin$/);

    const resetBtn = page.getByRole('button', { name: 'Reset Election' });
    await expect(resetBtn).toBeVisible();
    await resetBtn.focus();
    await resetBtn.click();

    const dialog = page.locator('.modal[role="dialog"]');
    await expect(dialog).toBeVisible();
    await expect(dialog).toHaveAttribute('aria-modal', 'true');
    const labelledBy = await dialog.getAttribute('aria-labelledby');
    expect(labelledBy).toBeTruthy();

    const initialInModal = await page.evaluate(() => {
      const modal = document.querySelector('.modal[role="dialog"]');
      return Boolean(modal && modal.contains(document.activeElement));
    });
    expect(initialInModal).toBe(true);

    // Tab forward multiple times and verify focus never leaves the modal
    for (let i = 0; i < 4; i += 1) {
      await page.keyboard.press('Tab');
      const inside = await page.evaluate(() => {
        const modal = document.querySelector('.modal[role="dialog"]');
        return Boolean(modal && modal.contains(document.activeElement));
      });
      expect(inside, `Tab step ${i + 1} stays trapped inside modal`).toBe(true);
    }

    // Shift+Tab backward and verify focus stays trapped inside the modal
    for (let i = 0; i < 2; i += 1) {
      await page.keyboard.press('Shift+Tab');
      const inside = await page.evaluate(() => {
        const modal = document.querySelector('.modal[role="dialog"]');
        return Boolean(modal && modal.contains(document.activeElement));
      });
      expect(inside, `Shift+Tab step ${i + 1} stays trapped inside modal`).toBe(true);
    }

    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();

    const returnedToResetBtn = await page.evaluate(() => (
      document.activeElement?.textContent?.trim() === 'Reset Election'
    ));
    expect(returnedToResetBtn).toBe(true);

    await uiLogout(page);
  });

  test('prefers-reduced-motion disables animations and transitions > 0.01s', async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.setViewportSize({ width: 1280, height: 844 });

    await page.goto('/login');
    await expect(page.locator('.login-card')).toBeVisible();

    const loginDurations = await page.evaluate(() => {
      const parseSeconds = (raw) => raw.split(',').map((part) => {
        const v = part.trim();
        if (v.endsWith('ms')) return parseFloat(v) / 1000;
        if (v.endsWith('s')) return parseFloat(v);
        return 0;
      });
      const card = document.querySelector('.login-card');
      const style = getComputedStyle(card);
      const maxAnim = Math.max(...parseSeconds(style.animationDuration));
      const maxTrans = Math.max(...parseSeconds(style.transitionDuration));
      const runningLong = document.getAnimations().filter((a) => {
        if (a.playState !== 'running') return false;
        const dur = a.effect?.getComputedTiming?.().duration;
        return typeof dur === 'number' && dur > 10;
      }).length;
      return { maxAnim, maxTrans, runningLong };
    });

    expect(loginDurations.maxAnim).toBeLessThanOrEqual(0.01);
    expect(loginDurations.maxTrans).toBeLessThanOrEqual(0.01);
    expect(loginDurations.runningLong).toBe(0);

    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await expect(page.locator('.admin-page-head p')).toContainText('updated');
    await expect(page.locator('.kpi-grid')).toBeVisible();

    const adminMotion = await page.evaluate(() => {
      const parseSeconds = (raw) => raw.split(',').map((part) => {
        const v = part.trim();
        if (v.endsWith('ms')) return parseFloat(v) / 1000;
        if (v.endsWith('s')) return parseFloat(v);
        return 0;
      });
      const selectors = ['.admin-page', '.welcome-card', '.kpi', 'button'];
      const violations = [];
      for (const sel of selectors) {
        const el = document.querySelector(sel);
        if (!el) continue;
        const style = getComputedStyle(el);
        const maxAnim = Math.max(...parseSeconds(style.animationDuration));
        const maxTrans = Math.max(...parseSeconds(style.transitionDuration));
        if (maxAnim > 0.01 || maxTrans > 0.01) {
          violations.push(`${sel}: anim=${maxAnim}s trans=${maxTrans}s`);
        }
      }
      const runningLong = document.getAnimations().filter((a) => {
        if (a.playState !== 'running') return false;
        const dur = a.effect?.getComputedTiming?.().duration;
        return typeof dur === 'number' && dur > 10;
      }).length;
      const firstKpiValue = document.querySelector('.kpi .kpi-value')?.textContent?.trim() || '';
      return { violations, runningLong, firstKpiValue };
    });

    expect(adminMotion.violations).toEqual([]);
    expect(adminMotion.runningLong).toBe(0);
    expect(Number(adminMotion.firstKpiValue)).toBeGreaterThan(0);

    await uiLogout(page);
  });
});
