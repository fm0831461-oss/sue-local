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
const SUPER_PASS = 'SuperTest!123';

async function completeClassViaApi(classNum) {
  const teacherToken = await apiLogin(`teacher.s${classNum}@sue-test.local`, TEACHER_PASS);
  const boy1Token = await apiLogin(`s${classNum}.boy1@sue-test.local`, STUDENT_PASS);
  const girl1Token = await apiLogin(`s${classNum}.girl1@sue-test.local`, STUDENT_PASS);

  // Step 1: Secretary (uncontested s{c}.boy1 -> advance-to-voting auto-finalizes Step 1 and moves to Step 2)
  expect((await apiRequest('POST', '/Election/nominate', boy1Token, { committeeId: 101 })).status).toBe(200);
  expect((await apiRequest('POST', `/Admin/classes/${classNum}/advance-to-voting?minutes=10`, teacherToken)).status).toBe(200);

  // Step 2: Assistant Secretary (uncontested s{c}.girl1 -> advance-to-voting auto-finalizes Step 2 and moves to Step 3)
  expect((await apiRequest('POST', '/Election/nominate', girl1Token, { committeeId: 102 })).status).toBe(200);
  expect((await apiRequest('POST', `/Admin/classes/${classNum}/advance-to-voting?minutes=10`, teacherToken)).status).toBe(200);

  // Step 3: 5 remaining committees (uncontested -> advance-to-voting closes, announce publishes winners)
  const nominees = [
    [`s${classNum}.boy2@sue-test.local`, 103],
    [`s${classNum}.boy3@sue-test.local`, 104],
    [`s${classNum}.girl2@sue-test.local`, 105],
    [`s${classNum}.girl3@sue-test.local`, 106],
    [`s${classNum}.boy4@sue-test.local`, 107],
  ];
  for (const [email, committeeId] of nominees) {
    const tok = await apiLogin(email, STUDENT_PASS);
    expect((await apiRequest('POST', '/Election/nominate', tok, { committeeId })).status).toBe(200);
  }
  expect((await apiRequest('POST', `/Admin/classes/${classNum}/advance-to-voting?minutes=10`, teacherToken)).status).toBe(200);
  expect((await apiRequest('POST', `/Admin/classes/${classNum}/announce`, teacherToken)).status).toBe(200);
}

test.describe('School round, winners, and election lifecycle', () => {
  test('completes full school round, displays school winners, and resets/restarts election cleanly', async ({ page }) => {
    const consoleErrors = [];
    const pageErrors = [];
    const conflictResponses = [];
    const nativeDialogs = [];

    page.on('dialog', (dialog) => {
      nativeDialogs.push(dialog.message());
      dialog.dismiss();
    });
    page.on('console', (msg) => {
      if (msg.type() === 'error') consoleErrors.push(msg.text());
    });
    page.on('pageerror', (err) => pageErrors.push(String(err)));
    page.on('response', (res) => {
      if (res.status() === 409) conflictResponses.push(`${res.status()} ${res.url()}`);
    });

    await resetAndStartElection();

    // Complete all 4 classes via API so 8 class winners (4M/4F) enter the school pool
    for (const c of [1, 2, 3, 4]) {
      await completeClassViaApi(c);
    }

    // SuperAdmin opens /admin/school-round and verifies pool shows (8)
    await uiLogin(page, 'superadmin@sue-test.local', SUPER_PASS);
    await page.goto('/admin/school-round');
    await expect(page.locator('h3', { hasText: 'Class winners taking part (8)' })).toBeVisible();

    // Start Secretary nomination via UI
    await page.click('button:has-text("Start Secretary nomination")');
    await expect(page.locator('button:has-text("Open Secretary voting")')).toBeVisible();

    // s1.boy1 nominates via UI on /school-round
    await uiLogout(page);
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await page.goto('/school-round');
    await page.click('button:has-text("Nominate myself")');
    await expect(page.locator('.modal h3')).toContainText('Confirm your nomination');
    await page.click('.modal button:has-text("Yes, nominate me")');
    await expect(page.locator('body')).toContainText('You are a candidate for school Secretary');

    // s2.boy1 nominates via API
    const s2Boy1Token = await apiLogin('s2.boy1@sue-test.local', STUDENT_PASS);
    expect((await apiRequest('POST', '/SchoolElection/nominate', s2Boy1Token)).status).toBe(200);

    // SuperAdmin opens Secretary voting via UI
    await uiLogout(page);
    await uiLogin(page, 'superadmin@sue-test.local', SUPER_PASS);
    await page.goto('/admin/school-round');
    await page.click('button:has-text("Open Secretary voting")');
    await expect(page.locator('button:has-text("Close voting")')).toBeVisible();

    // s1.boy1 votes for S1 Boy 1 via UI
    await uiLogout(page);
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await page.goto('/school-round');
    await page.locator('.pick-card', { hasText: 'S1 Boy 1' }).click();
    await page.click('button:has-text("Submit vote")');
    await expect(page.locator('.modal h3')).toContainText('Confirm your vote');
    await page.click('.modal button:has-text("Yes, submit my vote")');
    await expect(page.locator('body')).toContainText('Your vote is in. Thank you!');

    // SuperAdmin closes Secretary voting and opens Assistant nomination
    await uiLogout(page);
    await uiLogin(page, 'superadmin@sue-test.local', SUPER_PASS);
    await page.goto('/admin/school-round');
    await page.click('button:has-text("Close voting")');
    await expect(page.locator('.modal h3')).toContainText('Close voting?');
    await page.click('.modal button:has-text("Close voting")');
    await expect(page.locator('button:has-text("Open Assistant nomination")')).toBeVisible();
    await page.click('button:has-text("Open Assistant nomination")');
    await expect(page.locator('button:has-text("Open Assistant voting")')).toBeVisible();

    // s1.girl1 and s2.girl1 nominate for Assistant via API
    const s1Girl1Token = await apiLogin('s1.girl1@sue-test.local', STUDENT_PASS);
    const s2Girl1Token = await apiLogin('s2.girl1@sue-test.local', STUDENT_PASS);
    expect((await apiRequest('POST', '/SchoolElection/nominate', s1Girl1Token)).status).toBe(200);
    expect((await apiRequest('POST', '/SchoolElection/nominate', s2Girl1Token)).status).toBe(200);

    // SuperAdmin opens Assistant voting via UI
    await page.click('button:has-text("Open Assistant voting")');
    await expect(page.locator('button:has-text("Close voting")')).toBeVisible();

    // s1.girl1 votes for herself via API
    const girl1Me = await apiRequest('GET', '/SchoolElection/me', s1Girl1Token);
    expect(girl1Me.status).toBe(200);
    const s1Girl1Cand = girl1Me.json.ballot.find((c) => c.fullName.includes('S1 Girl 1'));
    expect(s1Girl1Cand).toBeTruthy();
    expect((await apiRequest('POST', '/SchoolElection/vote', s1Girl1Token, { candidateId: s1Girl1Cand.candidateId })).status).toBe(200);

    // SuperAdmin closes Assistant voting and opens Committees nomination
    await page.click('button:has-text("Close voting")');
    await expect(page.locator('.modal h3')).toContainText('Close voting?');
    await page.click('.modal button:has-text("Close voting")');
    await expect(page.locator('button:has-text("Open committees nomination")')).toBeVisible();
    await page.click('button:has-text("Open committees nomination")');
    await expect(page.locator('button:has-text("Fill empty committees automatically")')).toBeVisible();

    // Fill empty committees automatically, wait for completion, then open committees voting
    await Promise.all([
      page.waitForResponse((r) => r.url().includes('/SchoolElection/admin/assign-remaining') && r.status() === 200),
      page.click('button:has-text("Fill empty committees automatically")'),
    ]);
    await expect(page.locator('.toast', { hasText: 'got a candidate' })).toBeVisible();
    await Promise.all([
      page.waitForResponse((r) => r.url().includes('/SchoolElection/admin/open-committees-voting') && r.status() === 200),
      page.click('button:has-text("Open committees voting")'),
    ]);

    // If any committee has 2 candidates, stage is CommitteesVoting -> cast 1 vote via API then close voting
    const s1Boy1Token = await apiLogin('s1.boy1@sue-test.local', STUDENT_PASS);
    const commMe = await apiRequest('GET', '/SchoolElection/me', s1Boy1Token);
    expect(commMe.status).toBe(200);
    if (commMe.json.stage === 'CommitteesVoting') {
      const picks = commMe.json.committees.map((c) => ({
        committeeId: c.committeeId,
        candidateId: c.candidates[0].candidateId,
      }));
      expect((await apiRequest('POST', '/SchoolElection/vote-committees', s1Boy1Token, { picks })).status).toBe(200);
      await page.click('button:has-text("Close voting")');
      await expect(page.locator('.modal h3')).toContainText('Close voting?');
      await page.click('.modal button:has-text("Close voting")');
    }

    // Announce winners
    await expect(page.locator('button:has-text("Announce winners")')).toBeVisible();
    await page.click('button:has-text("Announce winners")');
    await expect(page.locator('body')).toContainText('Announced to the students.');

    // Verify /admin/winners shows all 7 school-wide winner cards with non-empty .winner-class
    await page.goto('/admin/winners');
    const adminSchoolCards = page.locator('.winners-grid.school .winner-card');
    await expect(adminSchoolCards).toHaveCount(7);
    const classLabels = await adminSchoolCards.locator('.winner-class').allTextContents();
    expect(classLabels.length).toBe(7);
    for (const label of classLabels) {
      expect(label.trim().length).toBeGreaterThan(0);
    }

    // Verify non-winner student sees all 7 school-wide winner cards on /school-round
    await uiLogout(page);
    await uiLogin(page, 's1.boy3@sue-test.local', STUDENT_PASS);
    await page.goto('/school-round');
    await expect(page.locator('.winners-grid.school .winner-card')).toHaveCount(7);

    // ------------------------------------------------------------------
    // Election Reset & Start lifecycle
    // ------------------------------------------------------------------
    await uiLogout(page);
    await uiLogin(page, 'superadmin@sue-test.local', SUPER_PASS);
    await expect(page).toHaveURL(/\/admin$/);

    // Reset election via UI modal -> 0 HTTP 409s and 0 console errors
    await page.click('button:has-text("Reset Election")');
    await expect(page.locator('.modal h3')).toContainText('Reset Current Election?');
    await page.click('.modal button:has-text("Yes, Reset Election")');
    await expect(page.locator('body')).toContainText('No active election.');
    await expect(page.locator('button:has-text("Start New Election")')).toBeEnabled();
    expect(conflictResponses).toEqual([]);

    // Student visits /results when no active election exists -> clean error message, not stuck on Loading, no SUE.Election leak
    await uiLogout(page);
    await uiLogin(page, 's1.boy1@sue-test.local', STUDENT_PASS);
    await page.goto('/results');
    await expect(page.locator('.error')).toContainText('No active election is currently open.');
    await expect(page.locator('body')).not.toContainText('SUE.Election');
    // The 409 on /Election/results when no election is active is expected; clear before verifying Start New Election
    consoleErrors.length = 0;
    conflictResponses.length = 0;

    // SuperAdmin starts a new election via UI modal -> KPI dashboard loads cleanly
    await uiLogout(page);
    await uiLogin(page, 'superadmin@sue-test.local', SUPER_PASS);
    await page.click('button:has-text("Start New Election")');
    await expect(page.locator('.modal h3')).toContainText('Start New Election?');
    await page.click('.modal button:has-text("Confirm Start")');
    await expect(page.locator('.kpi-grid')).toBeVisible();
    await expect(page.locator('button:has-text("Reset Election")')).toBeEnabled();

    expect(nativeDialogs).toEqual([]);
    expect(conflictResponses).toEqual([]);
    expect(consoleErrors).toEqual([]);
    expect(pageErrors).toEqual([]);
  });
});
