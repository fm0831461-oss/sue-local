import { test, expect } from '@playwright/test';
import { apiLogin, apiRequest, resetAndStartElection, uiLogin } from './helpers.js';

const STUDENT_PASS = 'StudentTest!123';
const TEACHER_PASS = 'TeacherTest!123';

test.describe('Background refresh ordering', () => {
  test('a slow background poll never overwrites the fresher data loaded after an admin action', async ({ page }) => {
    await resetAndStartElection();

    // S1 Secretary (boy1) and Assistant (girl1) win unopposed, so the school round can start.
    const teacher = await apiLogin('teacher.s1@sue-test.local', TEACHER_PASS);
    for (const [email, committeeId] of [['s1.boy1@sue-test.local', 101], ['s1.girl1@sue-test.local', 102]]) {
      const token = await apiLogin(email, STUDENT_PASS);
      expect((await apiRequest('POST', '/Election/nominate', token, { committeeId })).status).toBe(200);
      expect((await apiRequest('POST', '/Admin/classes/1/advance-to-voting?minutes=30', teacher)).status).toBe(200);
    }

    await uiLogin(page, 'superadmin@sue-test.local', 'SuperTest!123');
    await page.goto('/admin/school-round');
    const notStarted = page.getByText('The school round has not started.');
    await expect(notStarted).toBeVisible();

    // Hold the next background poll: answer it 3 s later with the state it read before the action (NotStarted).
    let holdNext = true;
    let releaseHeld;
    const heldDone = new Promise((resolve) => { releaseHeld = resolve; });
    let markHeld;
    const pollHeld = new Promise((resolve) => { markHeld = resolve; });
    await page.route('**/api/SchoolElection/admin/status', async (route) => {
      if (!holdNext) return route.continue();
      holdNext = false;
      const stale = await route.fetch();
      markHeld();
      await new Promise((r) => setTimeout(r, 3000));
      await route.fulfill({ response: stale });
      releaseHeld();
    });

    await pollHeld;   // the 5 s auto refresh is now in flight with NotStarted data
    await page.click('button:has-text("Start Secretary nomination")');
    const nominationText = page.getByText('Class winners are nominating themselves for school Secretary.');
    await expect(nominationText).toBeVisible();

    // Check right after the stale response landed, without retrying: the next 5 s poll would hide a revert.
    await heldDone;
    await page.waitForTimeout(300);
    expect(await notStarted.count()).toBe(0);
    expect(await nominationText.count()).toBe(1);
  });
});
