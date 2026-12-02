/*
  يوزّع المدرسين (رول Teacher بتاع SUE) على الفصول: كل مدرس = فصل واحد بس.

  - عمرو حامد   -> S1
  - سمير أحمد   -> S3
  - باقي الفصول -> عشوائي على باقي المدرسين (من غير تكرار)

  السكريبت ما بيغيّرش حاجة في الداتابيز. بيطبع جدول التوزيع + سطور JSON
  تنسخها في  Backend/appsettings.json  جوه  "Sue" -> "TeacherClasses".
  شغّله تاني لو عايز توزيع عشوائي مختلف.
*/
SET NOCOUNT ON;

DECLARE @be           NVARCHAR(50) = N'SUE';
DECLARE @teacherRole  BIGINT = (SELECT TOP 1 Id FROM dbo.Roles WHERE BusinessEntity = @be AND RoleName = N'Teacher');
DECLARE @studentRole  BIGINT = (SELECT TOP 1 Id FROM dbo.Roles WHERE BusinessEntity = @be AND RoleName = N'Student');

IF @teacherRole IS NULL OR @studentRole IS NULL
BEGIN
    RAISERROR(N'رول Teacher أو Student بتاع SUE مش موجود في dbo.Roles', 16, 1);
    RETURN;
END

-- ===== الفصول اللي فيها طلاب (غيّر الاستثناءات لو محتاج)
IF OBJECT_ID('tempdb..#C') IS NOT NULL DROP TABLE #C;
SELECT DISTINCT c.Id AS ClassId, LTRIM(RTRIM(c.ClassName)) AS ClassName
INTO #C
FROM dbo.Tbl_Class c
JOIN dbo.StudentExtension se ON se.ClassId = c.Id
JOIN dbo.Account a ON a.Id = se.AccountId AND a.RoleId = @studentRole
WHERE c.ClassName NOT IN (N'Class_Graduate_2026', N'Class_Trainees');

-- ===== المدرسين
IF OBJECT_ID('tempdb..#T') IS NOT NULL DROP TABLE #T;
SELECT a.Id AS AccountId, l.Email AS LoginEmail, a.FullNameEN, a.FullNameAR,
       CAST(NULL AS NVARCHAR(100)) AS ClassName
INTO #T
FROM dbo.Account a
JOIN dbo.Login l ON l.AccountId = a.Id AND l.StatusId = 1
WHERE a.RoleId = @teacherRole AND a.IsActive = 1;

-- ===== تشخيص: اتأكد من الأرقام والأسماء
SELECT (SELECT COUNT(*) FROM #T) AS Teachers, (SELECT COUNT(*) FROM #C) AS ClassesWithStudents;
SELECT ClassName FROM #C ORDER BY ClassName;          -- لازم يظهر S1 و S3
SELECT AccountId, LoginEmail, FullNameEN, FullNameAR FROM #T ORDER BY FullNameEN;

-- ===== التثبيت: عمرو حامد -> S1 ، سمير أحمد -> S3
-- (لو الاسم مكتوب بشكل تاني عدّل شرط الـ LIKE)
UPDATE #T SET ClassName = N'S1'
WHERE ClassName IS NULL AND (FullNameEN LIKE N'%Amr%Hamed%' OR FullNameEN LIKE N'%Amr%Hamid%' OR FullNameAR LIKE N'%عمرو%حامد%')
  AND EXISTS (SELECT 1 FROM #C WHERE ClassName = N'S1');

UPDATE #T SET ClassName = N'S3'
WHERE ClassName IS NULL AND (FullNameEN LIKE N'%Samir%Ahmed%' OR FullNameEN LIKE N'%Sameer%Ahmed%' OR FullNameAR LIKE N'%سمير%احمد%' OR FullNameAR LIKE N'%سمير%أحمد%')
  AND EXISTS (SELECT 1 FROM #C WHERE ClassName = N'S3');

IF NOT EXISTS (SELECT 1 FROM #T WHERE ClassName = N'S1') PRINT N'تحذير: عمرو حامد أو الفصل S1 مش متلاقي';
IF NOT EXISTS (SELECT 1 FROM #T WHERE ClassName = N'S3') PRINT N'تحذير: سمير أحمد أو الفصل S3 مش متلاقي';

-- ===== الباقي عشوائي: فصول لسه من غير مدرس  x  مدرسين لسه من غير فصل
;WITH freeClasses AS (
    SELECT ClassName, ROW_NUMBER() OVER (ORDER BY NEWID()) AS rn
    FROM #C WHERE ClassName NOT IN (SELECT ClassName FROM #T WHERE ClassName IS NOT NULL)
),
freeTeachers AS (
    SELECT AccountId, ROW_NUMBER() OVER (ORDER BY NEWID()) AS rn
    FROM #T WHERE ClassName IS NULL
)
UPDATE t SET t.ClassName = fc.ClassName
FROM #T t
JOIN freeTeachers ft ON ft.AccountId = t.AccountId
JOIN freeClasses fc ON fc.rn = ft.rn;

-- ===== النتيجة
SELECT t.ClassName, t.FullNameEN, t.FullNameAR, t.LoginEmail
FROM #T t ORDER BY t.ClassName;

SELECT c.ClassName AS ClassWithoutTeacher
FROM #C c WHERE c.ClassName NOT IN (SELECT ClassName FROM #T WHERE ClassName IS NOT NULL);

SELECT FullNameEN AS TeacherWithoutClass, LoginEmail
FROM #T WHERE ClassName IS NULL;

-- ===== انسخ الناتج ده في appsettings.json -> Sue -> TeacherClasses
SELECT STRING_AGG(
         CONCAT(N'      { "Email": "', REPLACE(LoginEmail, '"', ''), N'", "ClassName": "', ClassName, N'" }'),
         N',' + CHAR(13) + CHAR(10)) WITHIN GROUP (ORDER BY ClassName) AS TeacherClassesJson
FROM #T WHERE ClassName IS NOT NULL;
