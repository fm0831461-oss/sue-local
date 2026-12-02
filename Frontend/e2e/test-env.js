// Single source of truth for where the E2E suite runs.
// Playwright (playwright.config.js -> webServer) starts its OWN backend and vite dev server on these ports, so the
// browser and the API helpers can only ever talk to a backend that uses the validated *_Test database.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
export const repoRoot = path.resolve(__dirname, '..', '..');
export const frontendRoot = path.resolve(__dirname, '..');

function port(name, fallback) {
  const raw = process.env[name];
  if (raw === undefined || raw === '') return fallback;
  const n = Number(raw);
  if (!Number.isInteger(n) || n < 1 || n > 65535) throw new Error(`${name} must be a TCP port, got '${raw}'.`);
  return n;
}

export const E2E_API_PORT = port('E2E_API_PORT', 5055);
export const E2E_WEB_PORT = port('E2E_WEB_PORT', 5174);
export const E2E_BACKEND_ORIGIN = `http://localhost:${E2E_API_PORT}`;
export const E2E_WEB_ORIGIN = `http://localhost:${E2E_WEB_PORT}`;
export const API_URL = `${E2E_BACKEND_ORIGIN}/api`;
export const HUB_URL = `${E2E_BACKEND_ORIGIN}/hubs/voting`;

export function resolveDotnetBin() {
  const userDotnet = path.join(os.homedir(), '.dotnet', 'dotnet');
  return fs.existsSync(userDotnet) ? userDotnet : 'dotnet';
}

// Quick pre-check: returns the test connection string, or throws when it is missing or ANY catalog value in it
// (Database= / Initial Catalog=, possibly repeated) does not end with _Test. The authoritative check is
// validateEffectiveTestDatabase() below, which asks SqlClient itself.
export function requireTestConnectionString() {
  const connStr = process.env.ConnectionStrings__SchoolElectionsDB;
  if (!connStr) {
    throw new Error(
      'ConnectionStrings__SchoolElectionsDB is not set. Source your test env file (e.g. set -a; source ~/.sue-e2e/env; set +a) before running E2E tests.'
    );
  }
  const names = [...connStr.matchAll(/(?:^|;)\s*(?:Database|Initial\s+Catalog)\s*=\s*([^;]*)/gi)].map((m) => m[1].trim());
  const bad = names.length === 0 ? '' : names.find((n) => !n.endsWith('_Test'));
  if (names.length === 0 || bad !== undefined) {
    throw new Error(
      `REFUSING TO RUN E2E TESTS: Database '${bad ?? ''}' in ConnectionStrings__SchoolElectionsDB does not end with '_Test'.`
    );
  }
  return connStr;
}

// Authoritative guard, run synchronously before Playwright starts any server: the E2E seeder resolves the
// EFFECTIVE catalog with SqlConnectionStringBuilder (exactly what the backend's SqlClient will use) and exits
// non-zero unless it ends with _Test. It never touches the database in this mode.
export function validateEffectiveTestDatabase() {
  const seederProj = path.join(repoRoot, 'Tests', 'SchoolElections.E2ESeeder', 'SchoolElections.E2ESeeder.csproj');
  try {
    execFileSync(resolveDotnetBin(), ['run', '--project', seederProj, '--', '--validate-only'], {
      cwd: repoRoot,
      env: process.env,
      stdio: ['ignore', 'pipe', 'pipe'],
      encoding: 'utf8',
    });
  } catch (err) {
    const reason = `${err.stderr || ''}${err.stdout || ''}`.trim().split('\n').filter(Boolean).slice(-3).join(' ');
    throw new Error(`REFUSING TO RUN E2E TESTS: the test database check failed. ${reason || err.message}`);
  }
}

export function requireJwtKey() {
  const key = process.env.Jwt__Key;
  if (!key || Buffer.byteLength(key, 'utf8') < 32) {
    throw new Error('Jwt__Key is not set (or shorter than 32 bytes). Source your test env file before running E2E tests.');
  }
  return key;
}
