import { defineConfig } from '@playwright/test';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {
  API_URL,
  E2E_BACKEND_ORIGIN,
  E2E_WEB_ORIGIN,
  E2E_WEB_PORT,
  HUB_URL,
  frontendRoot,
  repoRoot,
  requireJwtKey,
  requireTestConnectionString,
  resolveDotnetBin,
  validateEffectiveTestDatabase,
} from './e2e/test-env.js';

function findCachedChromium() {
  if (process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH) {
    return process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH;
  }
  const cacheDir = path.join(os.homedir(), '.cache', 'ms-playwright');
  if (!fs.existsSync(cacheDir)) return undefined;
  const entries = fs.readdirSync(cacheDir)
    .filter((name) => name.startsWith('chromium-'))
    .sort()
    .reverse();
  for (const dir of entries) {
    const candidate = path.join(cacheDir, dir, 'chrome-linux64', 'chrome');
    if (fs.existsSync(candidate)) return candidate;
  }
  return undefined;
}

// Refuse to start anything unless the connection string targets a *_Test database.
const testConnectionString = requireTestConnectionString();
const jwtKey = requireJwtKey();
// The config is loaded again inside each worker process; the servers were already guarded by the main process.
if (!process.env.TEST_WORKER_INDEX) validateEffectiveTestDatabase();

const executablePath = findCachedChromium();

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  globalSetup: './e2e/global-setup.js',
  reporter: [['list']],
  // Dedicated servers for the suite: never reuse whatever happens to listen on these ports.
  webServer: [
    {
      command: `"${resolveDotnetBin()}" run --project Backend/SchoolElections.csproj --no-launch-profile`,
      cwd: repoRoot,
      // Unauthenticated GET answers 401 once the API is up.
      url: `${API_URL}/Voting/status`,
      reuseExistingServer: false,
      timeout: 180_000,
      stdout: 'ignore',
      stderr: 'pipe',
      env: {
        ...process.env,
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: E2E_BACKEND_ORIGIN,
        ConnectionStrings__SchoolElectionsDB: testConnectionString,
        Jwt__Key: jwtKey,
        Cors__AllowedOrigins__0: E2E_WEB_ORIGIN,
      },
    },
    {
      command: `npx vite --port ${E2E_WEB_PORT} --strictPort`,
      cwd: frontendRoot,
      url: E2E_WEB_ORIGIN,
      reuseExistingServer: false,
      timeout: 60_000,
      env: {
        ...process.env,
        VITE_API_BASE_URL: API_URL,
        VITE_HUB_URL: HUB_URL,
      },
    },
  ],
  use: {
    baseURL: E2E_WEB_ORIGIN,
    headless: true,
    screenshot: 'only-on-failure',
    trace: 'retain-on-failure',
    launchOptions: executablePath ? { executablePath } : {},
  },
});
