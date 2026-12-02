# SUE على داتابيز ElsewedySchoolSysDB

المشروع اتعاد بناؤه عشان يشتغل على الداتابيز الجديدة. مفيش migrations ومفيش جداول بتتعمل من التطبيق.

## التشغيل
1. عدّل `Backend/appsettings.json`: الـ connection string وقسم `Sue`.
2. شغّل `Backend/Scripts/seed_sue_lookups.sql`. هو بيوريك إيه الناقص في `dbo.Status`، وبيعرض صفوف `SUE.Election` وأنواع الغياب والـ Sessions.
3. لازم يكون فيه صف واحد بس في `SUE.Election` فيه `IsActive = 1`.
4. `cd Backend && dotnet run` وبعدين الـ frontend زي الأول.

## الجداول المستخدمة
| الجدول | الاستخدام |
|---|---|
| `SUE.Election` | الانتخابات النشطة، وفيه كمان حالة جولة المدرسة (SchoolStage / SchoolRound / SchoolDeadline / SchoolAnnounced) |
| `SUE.Phase` | صف لكل (انتخابات + فصل + لجنة + دور). الفصل `NULL` معناه جولة المدرسة. الإعادة (revote) = صف جديد بـ RoundNo + 1 |
| `SUE.Candidate` | المرشحين، و`IsWinner` بيحدد الفايز |
| `SUE.Vote` | الأصوات (VoterId + CandidateId + PhaseId) |
| `dbo.Status` | اللجان (Leader, Co-Leader, ...) وحالات الـ Phase (Nomination, Voting, Closed, Announced) |
| `dbo.Account`, `dbo.Login`, `dbo.StudentExtension`, `dbo.Tbl_Class` | الحسابات والفصول |
| `dbo.AbsenceRecords` | بديل جدول الـ Block |

## اللي اتشال
- Notifications (الـ controller والـ banner)
- Reopen vote
- Remind me (تذكير اللي ما صوتوش)
- جدول BlockedStudents، وجداول VoteSubmissions و VoteDrafts و ClassCommitteeResults و SchoolRoundResults و SchoolNominees و RevoteEligibleCandidates و AuditLog
- SchoolRoundController القديم (الـ frontend ما كانش بيستخدمه)

## اللي بقى محسوب من باقي الجداول
- **مين صوّت:** من `SUE.Vote.VoterId`، فمفيش VoteSubmissions.
- **الفايزين:** `Candidate.IsWinner`.
- **التعادل:** بيتحسب من الأصوات. لو متعادلين، "Start revote" بيعمل Phase جديد للجان المتعادلة بس.
- **مرحلة الفصل (Secretary → Assistant → Committees):** مش متخزنة. هي أول مرحلة لجانها مش كلها `Announced`.
- **جنس الطالب (للمساعد المعاكس للسكرتير):** من الرقم القومي، الخانة 13 فردي = ولد وزوجي = بنت.
- **مجموعة المتأهلين لجولة المدرسة:** فايزين Leader و Co-Leader في الفصول.
- **المسودة (draft) للتصويت:** في الذاكرة (IMemoryCache) ومش في الداتابيز. لو السيرفر عمل restart الطالب بيختار تاني.

## الغياب بدل الـ Block
- الطالب "محظور" لو عنده سجل في `AbsenceRecords` بتاريخ النهارده (بتوقيت المدرسة، `Sue:TimeZoneOffsetHours`).
- زرار "Mark absent" بيضيف سجل بـ `Sue:Absence:SessionId` و `Sue:Absence:AbsenceTypeId` و `lectuerID` = الأدمن.
- "Remove absence" بيمسح بس السجلات اللي التطبيق ضافها (نفس الـ Session والنوع). غيابات نظام الحضور الحقيقية ما بتتمسحش.
- الطالب الغايب مش بيتحسب في إجمالي الفصل ولا في المصوتين.

## الـ Roles والدخول
- الدخول كله من `dbo.Login` (الإيميل + الباسورد BCrypt أو نص عادي)، وبيانات المستخدم من `dbo.Account`.
- الرولات بتتحدد من `dbo.AccountRoles` (ومعرّفات الرولات من `dbo.Roles` حيث `BusinessEntity = 'SUE'`):
  - **Student** (`RoleId = 100`, `BusinessEntityName = 'SUE'` أو `'100'`) = طالب.
  - **Teacher** (`RoleId = 99`, `BusinessEntityName = 'SUE'` فقط، مع تجاهل `'General'`، وبشرط وجود الحساب في `Sue:AllowedTeacherIds`) = مدرس الفصل (جوه الكود اسمه Admin).
  - **Admin** (`RoleId = 98`, `BusinessEntityName = 'SUE'` أو `'General'`) = سويلم ورشا (جوه الكود اسمه SuperAdmin، وعلى الشاشة "Admin").
- كل مدرس مربوط بفصله تلقائياً من جدول `dbo.ReviewerSupervisorClassAssignment` (`StatusId = 1`). مفيش شاشة اختيار فصل، والمدرس بيتوجه مباشرةً لصفحة فصله ومش بيشوف فصول غيره.
- مدرس مش معيّن على فصل أو معيّن على أكثر من فصل مش بيعرف يدخل (بيظهرله رسالة واضحة).
- جولة المدرسة بيديرها الـ Admin بس، والمدرس بيشوفها فقط.

## ملاحظات
- الكود اتكتب من غير ما اتعمله build. أول `dotnet build` ممكن يطلّع أخطاء بسيطة لازم تتصلح.
- لو `dbo.AbsenceRecords` فيها أعمدة NOT NULL تانية غير اللي في الـ ERD، الـ insert هيفشل.
