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

const CONNECTION_STRING_NAME = 'ConnectionStrings__SchoolElectionsDB';
const SEEDER_PROJECT = path.join(repoRoot, 'Tests', 'SchoolElections.E2ESeeder', 'SchoolElections.E2ESeeder.csproj');

// Splits an ADO.NET connection string into [key, value] pairs the way SqlClient's parser does: values may be quoted
// with ' or " (a doubled quote is a literal quote) and may then contain ';' and '='; '==' in a key is a literal '='.
// Keys come back lower-cased with whitespace collapsed. Throws on anything it can't parse.
export function parseConnectionString(connStr) {
  const pairs = [];
  const s = connStr;
  const n = s.length;
  const isSpace = (c) => c === ' ' || c === '\t' || c === '\r' || c === '\n';
  let i = 0;
  while (i < n) {
    while (i < n && (s[i] === ';' || isSpace(s[i]))) i++;
    if (i >= n) break;
    let key = '';
    for (;;) {
      if (i >= n) throw new Error('a key without "=".');
      if (s[i] === '=') {
        if (s[i + 1] === '=') { key += '='; i += 2; continue; }
        break;
      }
      if (s[i] === ';') throw new Error('a key without "=".');
      key += s[i++];
    }
    i++;   // '='
    while (i < n && isSpace(s[i])) i++;
    let value = '';
    if (s[i] === '"' || s[i] === "'") {
      const quote = s[i++];
      for (;;) {
        if (i >= n) throw new Error('an unterminated quoted value.');
        if (s[i] === quote) {
          if (s[i + 1] === quote) { value += quote; i += 2; continue; }
          i++;
          break;
        }
        value += s[i++];
      }
      while (i < n && isSpace(s[i])) i++;
      if (i < n && s[i] !== ';') throw new Error('text after a quoted value.');
    } else {
      while (i < n && s[i] !== ';') value += s[i++];
      value = value.trim();
    }
    pairs.push([key.trim().replace(/\s+/g, ' ').toLowerCase(), value]);
  }
  return pairs;
}

// Quick pre-check: returns the test connection string, or throws when it is missing, can't be parsed, or ANY catalog
// value in it (Database= / Initial Catalog=, possibly repeated) does not end with _Test. Quoted values are parsed, so
// catalog-like text inside e.g. a quoted password is not mistaken for the catalog. The authoritative check is the
// seeder's --validate-only mode (SqlClient's own parser), see validateEffectiveTestDatabase() / backendServerCommand().
export function requireTestConnectionString() {
  const connStr = process.env[CONNECTION_STRING_NAME];
  if (!connStr) {
    throw new Error(
      `${CONNECTION_STRING_NAME} is not set. Source your test env file (e.g. set -a; source ~/.sue-e2e/env; set +a) before running E2E tests.`
    );
  }
  let pairs;
  try {
    pairs = parseConnectionString(connStr);
  } catch (err) {
    throw new Error(`REFUSING TO RUN E2E TESTS: ${CONNECTION_STRING_NAME} can't be parsed: ${err.message}`);
  }
  const names = pairs.filter(([k]) => k === 'database' || k === 'initial catalog').map(([, v]) => v);
  const bad = names.length === 0 ? '' : names.find((v) => !v.endsWith('_Test'));
  if (names.length === 0 || bad !== undefined) {
    throw new Error(
      `REFUSING TO RUN E2E TESTS: Database '${bad ?? ''}' in ${CONNECTION_STRING_NAME} does not end with '_Test'.`
    );
  }
  return connStr;
}

// True for environment variables that ASP.NET Core maps onto the same configuration key as
// ConnectionStrings__SchoolElectionsDB (SQLCONNSTR_ / CUSTOMCONNSTR_ / ... prefixes, a literal
// "ConnectionStrings:SchoolElectionsDB", other casings, DOTNET_ / ASPNETCORE_ prefixed forms). Mirrors the seeder.
export function isConnectionStringAlias(name) {
  if (name === CONNECTION_STRING_NAME) return false;
  let key = name.replace(/^(DOTNET_|ASPNETCORE_)/i, '').split('__').join(':');
  key = key.replace(/^(SQLCONNSTR_|SQLAZURECONNSTR_|MYSQLCONNSTR_|CUSTOMCONNSTR_|POSTGRESQLCONNSTR_)/i, 'ConnectionStrings:');
  return key.toLowerCase() === 'connectionstrings:schoolelectionsdb';
}

// Playwright starts webServer commands with { ...process.env, ...webServer.env }, so an inherited alias can't be
// removed through webServer.env: delete it from this (runner) process instead. Returns the removed names.
export function scrubConnectionStringAliases(env = process.env) {
  const removed = Object.keys(env).filter(isConnectionStringAlias);
  for (const name of removed) delete env[name];
  return removed;
}

// Early, fast-failing guard at config load (main and worker processes alike: nothing in the environment can skip
// it): the E2E seeder resolves the EFFECTIVE catalog with SqlConnectionStringBuilder (exactly what the backend's
// SqlClient will use) and exits non-zero unless it ends with _Test or an alias is present. It never touches the DB.
export function validateEffectiveTestDatabase(env = process.env) {
  try {
    execFileSync(resolveDotnetBin(), ['run', '--project', SEEDER_PROJECT, '--', '--validate-only'], {
      cwd: repoRoot,
      env,
      stdio: ['ignore', 'pipe', 'pipe'],
      encoding: 'utf8',
    });
  } catch (err) {
    const reason = `${err.stderr || ''}${err.stdout || ''}`.trim().split('\n').filter(Boolean).slice(-3).join(' ');
    throw new Error(`REFUSING TO RUN E2E TESTS: the test database check failed. ${reason || err.message}`);
  }
}

// The backend webServer command: the same seeder check runs again in the SAME shell, with the SAME environment the
// backend gets, immediately before it; the backend only starts when the check succeeds. The connection string is
// passed through the environment only, never on the command line.
export function backendServerCommand() {
  const dotnet = `"${resolveDotnetBin()}"`;
  return `${dotnet} run --project "${SEEDER_PROJECT}" -- --validate-only && ` +
    `${dotnet} run --project Backend/SchoolElections.csproj --no-launch-profile`;
}

export function requireJwtKey() {
  const key = process.env.Jwt__Key;
  if (!key || Buffer.byteLength(key, 'utf8') < 32) {
    throw new Error('Jwt__Key is not set (or shorter than 32 bytes). Source your test env file before running E2E tests.');
  }
  return key;
}
