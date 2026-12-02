// Single source of truth for where the E2E suite runs.
// Playwright (playwright.config.js -> webServer) starts its OWN backend and vite dev server on these ports, so the
// browser and the API helpers can only ever talk to a backend that uses the validated *_Test database.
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

// Returns the test connection string, or throws when it is missing or does not target a database ending in _Test.
export function requireTestConnectionString() {
  const connStr = process.env.ConnectionStrings__SchoolElectionsDB;
  if (!connStr) {
    throw new Error(
      'ConnectionStrings__SchoolElectionsDB is not set. Source your test env file (e.g. set -a; source ~/.sue-e2e/env; set +a) before running E2E tests.'
    );
  }
  const match = /(?:Database|Initial Catalog)\s*=\s*([^;]+)/i.exec(connStr);
  const dbName = match ? match[1].trim() : '';
  if (!dbName || !dbName.endsWith('_Test')) {
    throw new Error(
      `REFUSING TO RUN E2E TESTS: Database '${dbName}' in ConnectionStrings__SchoolElectionsDB does not end with '_Test'.`
    );
  }
  return connStr;
}

export function requireJwtKey() {
  const key = process.env.Jwt__Key;
  if (!key || Buffer.byteLength(key, 'utf8') < 32) {
    throw new Error('Jwt__Key is not set (or shorter than 32 bytes). Source your test env file before running E2E tests.');
  }
  return key;
}
