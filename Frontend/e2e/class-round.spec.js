import { test, expect } from '@playwright/test';
import {
  apiRequest,
  apiLogin,
  resetAndStartElection,
  uiLogin,
  uiLogout,
} from './helpers.js';

const STUDENT_PASS = 'StudentTest!123';
const TEACHER_PASS = 'TeacherTest!123';

async function apiVoteStudent(email, choices, roundType = 'Normal', roundNumber = 1) {
  const token = await apiLogin(email, STUDENT_PASS);
  for (const [committeeId, candidateId] of Object.entries(choices)) {
    const draft = await apiRequest(
      'PUT',
      `/Voting/draft?roundType=${roundType}&roundNumber=${roundNumber}`,
      token,
      { committeeId: Number(committeeId), candidateId: Number(candidateId) },
    );
    if (draft.status !== 200) {
      throw new Error(`Draft failed for ${email}: HTTP ${draft.status} ${draft.text}`);
    }
  }
  const submit = await apiRequest(
    'POST',
    `/Voting/submit?roundType=${roundType}&roundNumber=${roundNumber}`,
    token,
  );
  if (submit.status !== 200) {
    throw new Error(`Submit failed for ${email}: HTTP ${submit.status} ${submit.text}`);
  }
}

test.describe('Class round end-to-end flow', () => {
  test('nominate, vote, tie, revote, announce, opposite-gender rule, and final class winners', async ({ page }) => {
    const consoleErrors = [];
    const pageErrors = [];
    page.on('console', (msg) => {
      if (msg.type() === 'error') consoleErrors.push(msg.text());
    });
    page.on('pageerror', (err) => pageErrors.push(String(err)));

    await resetAndStartElection();

    // ------------------------------------------------------------------
    // Step 1: Secretary (Committee 101)
    // ------------------------------------------------------------------
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await expect(page).toHaveURL(/\/nominate$/);

    // Nominate s1.boy1 via UI modal
    await page.locator('button:has-text("Nominate myself")').first().click();
    await expect(page.locator('.modal h3')).toContainText('Confirm your nomination');
    await page.click('.modal button:has-text("Yes, nominate me")');
    await expect(page.locator('.info', { hasText: 'You are running for:' })).toBeVisible();

    // Nominate s1.boy2 via API
    const boy2Token = await apiLogin('s1.boy2@sue-test.local', STUDENT_PASS);
    const nomBoy2 = await apiRequest('POST', '/Election/nominate', boy2Token, { committeeId: 101 });
    expect(nomBoy2.status).toBe(200);

    // Teacher S1 opens voting via UI and verifies phase-aware button states
    await uiLogout(page);
    await uiLogin(page, 'teacher.s1@sue-test.local', TEACHER_PASS);
    await expect(page).toHaveURL(/\/admin\/class\/1$/);

    const openBtn = page.locator('button:has-text("Open Voting")');
    const closeBtn = page.locator('button:has-text("Close Voting (pause)")');
    const announceBtn = page.locator('button.primary', { hasText: 'Announce' });

    await expect(openBtn).toBeEnabled();
    await expect(closeBtn).toBeDisabled();
    await expect(announceBtn).toBeDisabled();

    await openBtn.click();
    await expect(page.locator('.phase-pill')).toContainText('Voting');
    await expect(openBtn).toBeDisabled();
    await expect(closeBtn).toBeEnabled();

    // s1.boy1 votes via UI
    await uiLogout(page);
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await page.goto('/vote');
    await expect(page.locator('.collapsible-header').first()).toBeVisible();
    await page.locator('.collapsible-header').first().click();
    await page.locator('.radio-row', { hasText: 'S1 Boy 1' }).click();
    await page.click('button:has-text("Done")');
    await expect(page.locator('.modal h3')).toContainText('Confirm your vote');
    await page.click('.modal button:has-text("Yes, submit my vote")');
    await expect(page.locator('h1')).toContainText('Thank you for voting!');

    // Reloading confirms submitted state persists
    await page.reload();
    await expect(page.locator('h1')).toContainText('Thank you for voting!');

    // /my-competitors hides vote counts while Voting is in progress
    await page.goto('/my-competitors');
    await expect(page.locator('.info')).toContainText('Results are hidden until');
    await expect(page.locator('body')).not.toContainText('votes)');

    // Fetch candidate IDs for committee 101 and create a 5-5 tie among the 10 active S1 students
    const boy2Ballot = await apiRequest('GET', '/Voting/ballot?roundType=Normal&roundNumber=1', boy2Token);
    expect(boy2Ballot.status).toBe(200);
    const cands101 = boy2Ballot.json[0].candidates;
    const boy1CandId = cands101.find((c) => c.studentName.includes('S1 Boy 1')).candidateId;
    const boy2CandId = cands101.find((c) => c.studentName.includes('S1 Boy 2')).candidateId;

    // 4 more for boy1 (total 5), 5 for boy2 (total 5)
    for (const email of [
      's1.boy2@sue-test.local',
      's1.boy3@sue-test.local',
      's1.boy4@sue-test.local',
      's1.boy5@sue-test.local',
    ]) {
      await apiVoteStudent(email, { 101: boy1CandId }, 'Normal', 1);
    }
    for (const email of [
      's1.girl1@sue-test.local',
      's1.girl2@sue-test.local',
      's1.girl3@sue-test.local',
      's1.girl4@sue-test.local',
      's1.girl5@sue-test.local',
    ]) {
      await apiVoteStudent(email, { 101: boy2CandId }, 'Normal', 1);
    }

    // Teacher closes voting and tries to announce -> tie detected (backend returns 400 by design)
    await uiLogout(page);
    await uiLogin(page, 'teacher.s1@sue-test.local', TEACHER_PASS);
    await expect(page).toHaveURL(/\/admin\/class\/1$/);
    await closeBtn.click();
    await expect(page.locator('.phase-pill')).toContainText('Voting closed');
    await expect(announceBtn).toBeEnabled();

    expect(consoleErrors).toEqual([]);
    const tieRespPromise = page.waitForResponse((r) => r.url().includes('/Admin/classes/1/announce'));
    await announceBtn.click();
    const tieResp = await tieRespPromise;
    expect(tieResp.status()).toBe(400);
    await expect(page.locator('h3', { hasText: 'Tie detected' })).toBeVisible();
    // Reset consoleErrors after the expected 400 tie response so any other error fails the test
    consoleErrors.length = 0;

    // Teacher starts revote via UI
    await page.click('button:has-text("Start Revote")');
    await expect(page.locator('.phase-pill')).toContainText('Voting');

    // s1.boy1 votes in revote via UI
    await uiLogout(page);
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await page.goto('/vote');
    await expect(page.locator('h1')).toContainText('Tie-break Revote');
    await page.locator('.collapsible-header').first().click();
    await page.locator('.radio-row', { hasText: 'S1 Boy 1' }).click();
    await page.click('button:has-text("Done")');
    await page.click('.modal button:has-text("Yes, submit my vote")');
    await expect(page.locator('h1')).toContainText('Thank you for voting!');

    // Remaining 9 students vote 5 more for boy1 (6 total) and 4 for boy2 (4 total)
    for (const email of [
      's1.boy2@sue-test.local',
      's1.boy3@sue-test.local',
      's1.boy4@sue-test.local',
      's1.boy5@sue-test.local',
      's1.girl1@sue-test.local',
    ]) {
      await apiVoteStudent(email, { 101: boy1CandId }, 'Revote', 2);
    }
    for (const email of [
      's1.girl2@sue-test.local',
      's1.girl3@sue-test.local',
      's1.girl4@sue-test.local',
      's1.girl5@sue-test.local',
    ]) {
      await apiVoteStudent(email, { 101: boy2CandId }, 'Revote', 2);
    }

    // Teacher closes revote and announces Step 1 -> advances to Step 2
    await uiLogout(page);
    await uiLogin(page, 'teacher.s1@sue-test.local', TEACHER_PASS);
    await closeBtn.click();
    await expect(page.locator('.phase-pill')).toContainText('Voting closed');
    await announceBtn.click();
    await expect(page.locator('body')).toContainText('Step 2 of 3');

    // s1.boy1 checks /my-competitors -> final vote counts now revealed (6 votes, 4 votes)
    await uiLogout(page);
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await page.goto('/my-competitors');
    await expect(page.locator('.info')).toContainText('final');
    await expect(page.locator('body')).toContainText('(6 votes)');
    await expect(page.locator('body')).toContainText('(4 votes)');

    // ------------------------------------------------------------------
    // Step 2: Assistant Secretary (Committee 102) - opposite-gender rule
    // ------------------------------------------------------------------
    await uiLogout(page);
    await uiLogin(page, 's1.boy3@sue-test.local', STUDENT_PASS);
    await expect(page).toHaveURL(/\/nominate$/);
    await expect(page.locator('body')).toContainText("You can't nominate yourself in this step.");
    await expect(page.locator('button:has-text("Nominate myself")').first()).toBeDisabled();

    // s1.girl1 nominates for Assistant (102); as an uncontested single candidate, advance-to-voting auto-finalizes Step 2
    const girl1Token = await apiLogin('s1.girl1@sue-test.local', STUDENT_PASS);
    expect((await apiRequest('POST', '/Election/nominate', girl1Token, { committeeId: 102 })).status).toBe(200);
    const teacherToken = await apiLogin('teacher.s1@sue-test.local', TEACHER_PASS);
    expect((await apiRequest('POST', '/Admin/classes/1/advance-to-voting?minutes=10', teacherToken)).status).toBe(200);

    // ------------------------------------------------------------------
    // Step 3: Other Committees (103..107)
    // ------------------------------------------------------------------
    const committeeNominees = [
      ['s1.boy3@sue-test.local', 103],
      ['s1.boy4@sue-test.local', 104],
      ['s1.girl2@sue-test.local', 105],
      ['s1.girl3@sue-test.local', 106],
      ['s1.girl4@sue-test.local', 107],
    ];
    for (const [email, committeeId] of committeeNominees) {
      const tok = await apiLogin(email, STUDENT_PASS);
      const r = await apiRequest('POST', '/Election/nominate', tok, { committeeId });
      expect(r.status).toBe(200);
    }

    // All 5 committees have 1 uncontested candidate: advance-to-voting closes voting, then announce publishes winners
    expect((await apiRequest('POST', '/Admin/classes/1/advance-to-voting?minutes=10', teacherToken)).status).toBe(200);
    expect((await apiRequest('POST', '/Admin/classes/1/announce', teacherToken)).status).toBe(200);

    // Student visits /results and sees all 7 class winner cards
    await page.goto('/results');
    await expect(page.locator('h1')).toContainText('Results are in!');
    await expect(page.locator('.winner-card')).toHaveCount(7);

    expect(consoleErrors).toEqual([]);
    expect(pageErrors).toEqual([]);
  });
});
