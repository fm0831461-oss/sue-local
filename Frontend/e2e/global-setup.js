import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..', '..');

function resolveDotnetBin() {
  const userDotnet = path.join(os.homedir(), '.dotnet', 'dotnet');
  return fs.existsSync(userDotnet) ? userDotnet : 'dotnet';
}

function assertTestDbConnectionString(connStr) {
  const match = /(?:Database|Initial Catalog)\s*=\s*([^;]+)/i.exec(connStr || '');
  const dbName = match ? match[1].trim() : '';
  if (!dbName || !dbName.endsWith('_Test')) {
    throw new Error(
      `REFUSING TO RUN E2E GLOBAL SETUP: Database '${dbName}' in ConnectionStrings__SchoolElectionsDB does not end with '_Test'.`
    );
  }
}

export default async function globalSetup() {
  const connStr = process.env.ConnectionStrings__SchoolElectionsDB;
  if (!connStr) {
    throw new Error(
      'ConnectionStrings__SchoolElectionsDB is not set. Source your test env file (e.g. source ~/.sue-e2e/env) before running E2E tests.'
    );
  }
  assertTestDbConnectionString(connStr);

  const dotnet = resolveDotnetBin();
  const seederProj = path.join(repoRoot, 'Tests', 'SchoolElections.E2ESeeder', 'SchoolElections.E2ESeeder.csproj');
  execFileSync(dotnet, ['run', '--project', seederProj, '--', '--reset'], {
    cwd: repoRoot,
    env: process.env,
    stdio: 'inherit',
  });

  // Warm the backend SQL connection pool after --reset so the first spec does not hit a terminated pooled connection.
  const apiUrl = (process.env.VITE_API_BASE_URL || process.env.E2E_API_URL || 'http://localhost:5000/api').replace(/\/+$/, '');
  for (let attempt = 0; attempt < 12; attempt++) {
    try {
      const res = await fetch(`${apiUrl}/Auth/login`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ email: 'superadmin@sue-test.local', password: 'SuperTest!123' }),
      });
      if (res.ok) return;
    } catch {
      // retry briefly
    }
    await new Promise((r) => setTimeout(r, 400));
  }
  throw new Error(`Backend at ${apiUrl} did not respond with 200 to SuperAdmin warmup login after reseed.`);
}
