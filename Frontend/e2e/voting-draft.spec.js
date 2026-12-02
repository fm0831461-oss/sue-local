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
});
