/*
  Seed script for the SUE (student union election) lookups in dbo.Status.

  The app finds committees and phase statuses BY NAME in dbo.Status (names are set in
  appsettings.json -> "Sue"). Run this once; it only inserts what is missing, so it is safe to re-run.

  Check the column list of dbo.Status first: if it has other NOT NULL columns, add them to the INSERT.
*/
SET NOCOUNT ON;

DECLARE @needed TABLE (StatusName NVARCHAR(100), OrderNo INT);
INSERT INTO @needed (StatusName, OrderNo) VALUES
  (N'Scientific Committee', 1500), (N'Cultural Committee', 1510), (N'Religious Committee', 1520),
  (N'Sports Committee', 1530), (N'Art Committee', 1540), (N'Leader', 1550), (N'Co-Leader', 1560),
  (N'Nomination', 1570), (N'Voting', 1580), (N'Closed', 1590), (N'Announced', 1600);

-- what is missing?
SELECT n.StatusName AS MissingFromStatus
FROM @needed n
WHERE NOT EXISTS (SELECT 1 FROM dbo.[Status] s WHERE LTRIM(RTRIM(s.StatusName)) = n.StatusName);

-- insert the missing ones (uncomment after checking the result above)
/*
INSERT INTO dbo.[Status] (StatusName, BusinessEntity, OrderNo)
SELECT n.StatusName, N'SUE', n.OrderNo
FROM @needed n
WHERE NOT EXISTS (SELECT 1 FROM dbo.[Status] s WHERE LTRIM(RTRIM(s.StatusName)) = n.StatusName);
*/

-- the election the app works on: exactly one row must have IsActive = 1
SELECT Id, Name, IsActive, SchoolStage, SchoolRound, SchoolAnnounced FROM SUE.Election;
/*
INSERT INTO SUE.Election (Name, IsActive, CreatedAt, SchoolStage, SchoolRound, SchoolAnnounced)
VALUES (N'Student Union Election 2026', 1, SYSUTCDATETIME(), N'NotStarted', 1, 0);
*/

-- the SUE roles: the app looks for Student / Teacher / Admin with BusinessEntity = 'SUE' (appsettings.json -> Sue:Roles)
SELECT Id, RoleName, BusinessEntity FROM dbo.Roles WHERE BusinessEntity = N'SUE';
-- the absence types (appsettings.json -> Sue:Absence:AbsenceTypeId)
SELECT * FROM dbo.tbl_absencetype;
-- the sessions (appsettings.json -> Sue:Absence:SessionId)
SELECT TOP 20 * FROM dbo.[Session];
