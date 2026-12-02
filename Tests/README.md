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

Start the backend and frontend in separate terminals:

```bash
source ~/.sue-e2e/env
ASPNETCORE_ENVIRONMENT=Development dotnet run --project Backend/SchoolElections.csproj
```

```bash
cd Frontend && npm run dev
```

Then run the Playwright suite:

```bash
source ~/.sue-e2e/env
cd Frontend && npm run test:e2e
```
