import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..', '..');

export const API_URL = (process.env.VITE_API_BASE_URL || process.env.E2E_API_URL || 'http://localhost:5000/api').replace(/\/+$/, '');
export const HUB_URL = (process.env.VITE_HUB_URL || `${API_URL.replace(/\/api$/, '')}/hubs/voting`).replace(/\/+$/, '');

function resolveDotnetBin() {
  const userDotnet = path.join(os.homedir(), '.dotnet', 'dotnet');
  return fs.existsSync(userDotnet) ? userDotnet : 'dotnet';
}

export function refreshDateFixtures() {
  const connStr = process.env.ConnectionStrings__SchoolElectionsDB;
  if (!connStr) return;

  const dotnet = resolveDotnetBin();
  const seederDll = path.join(repoRoot, 'Tests', 'SchoolElections.E2ESeeder', 'bin', 'Debug', 'net8.0', 'SchoolElections.E2ESeeder.dll');
  const seederProj = path.join(repoRoot, 'Tests', 'SchoolElections.E2ESeeder', 'SchoolElections.E2ESeeder.csproj');

  if (fs.existsSync(seederDll)) {
    execFileSync(dotnet, [seederDll, '--refresh-dates'], {
      cwd: repoRoot,
      env: process.env,
      stdio: 'inherit',
    });
  } else {
    execFileSync(dotnet, ['run', '--project', seederProj, '--', '--refresh-dates'], {
      cwd: repoRoot,
      env: process.env,
      stdio: 'inherit',
    });
  }
}

export async function apiRequest(method, endpoint, token = null, body = null) {
  const headers = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body !== null) headers['Content-Type'] = 'application/json';
  const res = await fetch(`${API_URL}${endpoint}`, {
    method,
    headers,
    body: body !== null ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  let json = null;
  try {
    json = JSON.parse(text);
  } catch {
    // plain text response
  }
  return { status: res.status, json, text };
}

export async function apiLogin(email, password) {
  const res = await apiRequest('POST', '/Auth/login', null, { email, password });
  if (res.status !== 200 || !res.json?.token) {
    throw new Error(`API login failed for ${email}: HTTP ${res.status} ${res.text}`);
  }
  return res.json.token;
}

export async function resetAndStartElection() {
  refreshDateFixtures();
  const superToken = await apiLogin('superadmin@sue-test.local', 'SuperTest!123');
  await apiRequest('POST', '/SuperAdmin/election/reset', superToken);
  const started = await apiRequest('POST', '/SuperAdmin/election/start', superToken);
  if (started.status !== 200) {
    throw new Error(`Failed to start election: HTTP ${started.status} ${started.text}`);
  }
  return superToken;
}

export async function uiLogin(page, email, password, expectSuccess = true) {
  await page.goto('/login');
  await page.fill('#email', email);
  await page.fill('#password', password);
  if (expectSuccess) {
    await Promise.all([
      page.waitForURL((url) => !url.pathname.endsWith('/login')),
      page.click('button[type="submit"]'),
    ]);
  } else {
    await page.click('button[type="submit"]');
  }
}

export async function uiLogout(page) {
  const btn = page.locator('button:has-text("Log out"), button[title="Log out"]').first();
  if (await btn.isVisible().catch(() => false)) {
    await Promise.all([
      page.waitForURL('**/login'),
      btn.click(),
    ]);
  } else {
    await page.evaluate(() => localStorage.clear());
    await page.goto('/login');
  }
}
