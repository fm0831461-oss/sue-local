import { test, expect } from '@playwright/test';
import { apiLogin, apiRequest, resetAndStartElection, uiLogin } from './helpers.js';

const STUDENT_PASS = 'StudentTest!123';
const TEACHER_PASS = 'TeacherTest!123';
const BALLOT = '/Voting/ballot?roundType=Normal&roundNumber=1';

test.describe('Class voting draft choices', () => {
  test('a quick re-pick is the choice the server records, even if the first save is slow', async ({ page }) => {
    await resetAndStartElection();

    for (const email of ['s1.boy1@sue-test.local', 's1.boy2@sue-test.local']) {
      const token = await apiLogin(email, STUDENT_PASS);
      expect((await apiRequest('POST', '/Election/nominate', token, { committeeId: 101 })).status).toBe(200);
    }
    const teacherToken = await apiLogin('teacher.s1@sue-test.local', TEACHER_PASS);
    expect((await apiRequest('POST', '/Admin/classes/1/advance-to-voting?minutes=30', teacherToken)).status).toBe(200);

    const voterToken = await apiLogin('s1.boy3@sue-test.local', STUDENT_PASS);
    const ballot = await apiRequest('GET', BALLOT, voterToken);
    expect(ballot.status).toBe(200);
    const boy2CandId = ballot.json[0].candidates.find((c) => c.studentName === 'S1 Boy 2').candidateId;

    // Hold the FIRST draft save for a while, so without serialization it reaches the server after the second one.
    let draftCalls = 0;
    await page.route('**/api/Voting/draft**', async (route) => {
      draftCalls += 1;
      if (draftCalls === 1) await new Promise((r) => setTimeout(r, 1500));
      await route.continue();
    });

    await uiLogin(page, 's1.boy3@sue-test.local', STUDENT_PASS);
    await page.goto('/vote');
    await page.locator('.collapsible-header').first().click();
    await page.locator('.radio-row', { hasText: 'S1 Boy 1' }).click();
    await page.locator('.radio-row', { hasText: 'S1 Boy 2' }).click();
    await expect(page.locator('.radio-row', { hasText: 'S1 Boy 2' }).locator('input')).toBeChecked();

    // Done unlocks only once the server has acknowledged the displayed choice.
    const done = page.locator('button:has-text("Done")');
    await expect(done).toBeEnabled({ timeout: 10_000 });
    const saved = await apiRequest('GET', BALLOT, voterToken);
    expect(saved.json[0].myDraftCandidateId).toBe(boy2CandId);

    await done.click();
    await expect(page.locator('.modal')).toContainText('S1 Boy 2');
    await page.click('.modal button:has-text("Yes, submit my vote")');
    await expect(page.locator('h1')).toContainText('Thank you for voting!');

    // The recorded vote is the one the confirmation dialog showed.
    const results = await apiRequest('GET', '/Admin/classes/1/results', teacherToken);
    expect(results.status).toBe(200);
    const committee = results.json.find((c) => c.committeeId === 101);
    expect(committee.candidates.find((c) => c.studentName === 'S1 Boy 2').voteCount).toBe(1);
    expect(committee.candidates.find((c) => c.studentName === 'S1 Boy 1').voteCount).toBe(0);
  });

  test('switching back while an older save is in flight keeps Done disabled until the server is idle and holds the shown choice', async ({ page }) => {
    await resetAndStartElection();

    for (const email of ['s1.boy1@sue-test.local', 's1.boy2@sue-test.local']) {
      const token = await apiLogin(email, STUDENT_PASS);
      expect((await apiRequest('POST', '/Election/nominate', token, { committeeId: 101 })).status).toBe(200);
    }
    const teacherToken = await apiLogin('teacher.s1@sue-test.local', TEACHER_PASS);
    expect((await apiRequest('POST', '/Admin/classes/1/advance-to-voting?minutes=30', teacherToken)).status).toBe(200);

    const voterToken = await apiLogin('s1.boy3@sue-test.local', STUDENT_PASS);
    const ballot = await apiRequest('GET', BALLOT, voterToken);
    const boy1CandId = ballot.json[0].candidates.find((c) => c.studentName === 'S1 Boy 1').candidateId;

    await uiLogin(page, 's1.boy3@sue-test.local', STUDENT_PASS);
    await page.goto('/vote');
    await page.locator('.collapsible-header').first().click();
    const boy1 = page.locator('.radio-row', { hasText: 'S1 Boy 1' });
    const boy2 = page.locator('.radio-row', { hasText: 'S1 Boy 2' });
    const done = page.locator('button:has-text("Done")');

    // A (Boy 1) is saved and acknowledged.
    await boy1.click();
    await expect(done).toBeEnabled();

    // Pick B (its save is held), then switch back to A: shown == acknowledged == A, but B is still on its way.
    let holdB = true;
    await page.route('**/api/Voting/draft**', async (route) => {
      if (holdB) {
        holdB = false;
        await new Promise((r) => setTimeout(r, 2000));
      }
      await route.continue();
    });
    await boy2.click();
    await boy1.click();
    await expect(boy1.locator('input')).toBeChecked();
    expect(await done.isDisabled()).toBe(true);   // checked at once: no retry

    // After B lands the page re-saves A; only then can the student confirm.
    await expect(done).toBeEnabled({ timeout: 10_000 });
    const saved = await apiRequest('GET', BALLOT, voterToken);
    expect(saved.json[0].myDraftCandidateId).toBe(boy1CandId);

    // Another tab changes the saved draft behind this page's back: the server refuses the confirmed pick.
    const boy2CandId = ballot.json[0].candidates.find((c) => c.studentName === 'S1 Boy 2').candidateId;
    expect((await apiRequest('PUT', '/Voting/draft', voterToken, { committeeId: 101, candidateId: boy2CandId })).status).toBe(200);
    await done.click();
    await expect(page.locator('.modal')).toContainText('S1 Boy 1');
    await page.click('.modal button:has-text("Yes, submit my vote")');
    await expect(page.getByText('Your selection changed, please review and confirm again.')).toBeVisible();
    await expect(page.locator('h1')).not.toContainText('Thank you for voting!');
    if (!(await boy2.isVisible())) await page.locator('.collapsible-header').first().click();
    await expect(boy2.locator('input')).toBeChecked();   // the page now shows what the server holds

    const results = await apiRequest('GET', '/Admin/classes/1/results', teacherToken);
    const committee = results.json.find((c) => c.committeeId === 101);
    expect(committee.candidates.every((c) => c.voteCount === 0)).toBe(true);
  });
});
