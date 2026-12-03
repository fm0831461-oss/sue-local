# SUE Test Environment and Test Suites

All automated tests run against a dedicated SQL Server test database whose name **must** end with `_Test` (for example `SUE_E2E_Test`). Both the seeder and integration test fixture refuse to run against any database name not ending in `_Test`.

## 1. Start SQL Server in Docker

Create an env file outside the repository (e.g. `~/.sue-e2e/env`, `chmod 600`):

```bash
export MSSQL_SA_PASSWORD="<strong-random-password>"
export ConnectionStrings__SchoolElectionsDB="Server=127.0.0.1,14333;Database=SUE_E2E_Test;User Id=sa;Password=${MSSQL_SA_PASSWORD};TrustServerCertificate=True;Encrypt=False;"
export Jwt__Key="<random-64-char-secret>"
export ASPNETCORE_URLS="http://localhost:5000"
```

Start the container:

```bash
source ~/.sue-e2e/env
docker run -d --name sue-e2e-mssql \
  -e ACCEPT_EULA=Y \
  -e "MSSQL_SA_PASSWORD=$MSSQL_SA_PASSWORD" \
  -e MSSQL_PID=Developer \
  -p 127.0.0.1:14333:1433 \
  mcr.microsoft.com/mssql/server:2022-latest
```

## 2. Seed the Test Database

Always run `dotnet` from the repository root (not inside `Backend/`):

```bash
source ~/.sue-e2e/env
dotnet run --project Tests/SchoolElections.E2ESeeder/SchoolElections.E2ESeeder.csproj -- --reset
```

Seeded fake test accounts:

- SuperAdmin: `superadmin@sue-test.local` / `SuperTest!123`
- Class Teachers (`Admin`): `teacher.s1@sue-test.local` .. `teacher.s4@sue-test.local` / `TeacherTest!123`
- Edge-case Teachers: `teacher.unassigned@sue-test.local`, `teacher.multi@sue-test.local`, `teacher.plain@sue-test.local` / `TeacherTest!123`
- Active Students: `s1.boy1..5@sue-test.local`, `s1.girl1..5@sue-test.local`, `s2..s4.boy1..4@sue-test.local`, `s2..s4.girl1..4@sue-test.local` / `StudentTest!123`
- Absent / Inactive Students: `s1.absent@sue-test.local`, `s1.inactive@sue-test.local` / `StudentTest!123`

## 3. Run Backend xUnit Integration Tests

```bash
source ~/.sue-e2e/env
dotnet test Tests/SchoolElections.Tests/SchoolElections.Tests.csproj
```

If `ConnectionStrings__SchoolElectionsDB` is not set, DB-backed tests skip automatically with a clear reason.

## 4. Run Frontend Playwright E2E Tests

Playwright starts its **own dedicated servers**; do not start the backend or `npm run dev` by hand for the suite:

- a test backend (`dotnet run --project Backend/SchoolElections.csproj --no-launch-profile`, from the repository root) on `http://localhost:5055`, using `ConnectionStrings__SchoolElectionsDB` and `Jwt__Key` from your env file;
- a Vite dev server on `http://localhost:5174` whose `VITE_API_BASE_URL` / `VITE_HUB_URL` point to that backend.

Every API helper and the browser only talk to these two servers. The test database is guarded twice, and nothing in the environment can skip either check:

1. When the Playwright config loads (in every Playwright process), it parses `ConnectionStrings__SchoolElectionsDB` (quoted values included) and runs the seeder in `--validate-only` mode, which resolves the **effective** database with `SqlConnectionStringBuilder` (repeated `Database=` / `Initial Catalog=` keys included) and aborts the run unless it ends with `_Test`.
2. The backend `webServer` command runs the same `--validate-only` check in the same shell, with exactly the environment the backend gets, and starts the backend only when it succeeds.

ASP.NET Core also reads the connection string from aliases such as `SQLCONNSTR_SchoolElectionsDB`, `CUSTOMCONNSTR_SchoolElectionsDB`, a variable literally named `ConnectionStrings:SchoolElectionsDB`, other letter casings, or `DOTNET_` / `ASPNETCORE_` prefixed forms. The Playwright config drops such inherited variables (with a warning) before starting anything, and `--validate-only` refuses while one is present. Playwright also refuses to start when `Jwt__Key` is missing, or when one of the two ports is already in use (an existing server is never reused).

You can run the same check by hand: `dotnet run --project Tests/SchoolElections.E2ESeeder/SchoolElections.E2ESeeder.csproj -- --validate-only` (it never touches the database).

```bash
set -a; source ~/.sue-e2e/env; set +a
cd Frontend && npm run test:e2e
```

Global setup reseeds the test database (`--reset`) before the specs run. Override the ports with `E2E_API_PORT` / `E2E_WEB_PORT` if 5055 / 5174 are taken.
