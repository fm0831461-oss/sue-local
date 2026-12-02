import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { API_URL, repoRoot, requireTestConnectionString, resolveDotnetBin } from './test-env.js';

function resetDatabase() {
  const dotnet = resolveDotnetBin();
  const seederProj = path.join(repoRoot, 'Tests', 'SchoolElections.E2ESeeder', 'SchoolElections.E2ESeeder.csproj');
  execFileSync(dotnet, ['run', '--project', seederProj, '--', '--reset'], {
    cwd: repoRoot,
    env: process.env,
    stdio: 'inherit',
  });
}

export default async function globalSetup() {
  requireTestConnectionString();

  // The dedicated test backend (webServer) is already running and holds pooled connections; dropping the database
  // under it occasionally times out, so try the reset once more before giving up.
  try {
    resetDatabase();
  } catch (err) {
    console.warn(`Database reset failed (${err.message.split('\n')[0]}); retrying once...`);
    resetDatabase();
  }

  // Warm the backend SQL connection pool after --reset so the first spec does not hit a terminated pooled connection.
  for (let attempt = 0; attempt < 12; attempt++) {
    try {
      const res = await fetch(`${API_URL}/Auth/login`, {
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
  throw new Error(`Backend at ${API_URL} did not respond with 200 to SuperAdmin warmup login after reseed.`);
}
