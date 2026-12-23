using Microsoft.EntityFrameworkCore;

namespace SchoolElections.Models;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Login> Logins => Set<Login>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<AccountRole> AccountRoles => Set<AccountRole>();
    public DbSet<ReviewerSupervisorClassAssignment> ReviewerSupervisorClassAssignments => Set<ReviewerSupervisorClassAssignment>();
    public DbSet<StudentExtension> StudentExtensions => Set<StudentExtension>();
    public DbSet<TblClass> TblClasses => Set<TblClass>();
    public DbSet<Status> Statuses => Set<Status>();
    public DbSet<AbsenceRecord> AbsenceRecords => Set<AbsenceRecord>();

    public DbSet<Election> Elections => Set<Election>();
    public DbSet<Phase> Phases => Set<Phase>();
    public DbSet<Candidate> Candidates => Set<Candidate>();
    public DbSet<Vote> Votes => Set<Vote>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Existing dbo tables are owned by the main school system (read-only here).
        // Exclude them from EF migrations so migrations only manage the SUE schema.
        b.Entity<Account>(e =>
        {
            e.ToTable("Account", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        b.Entity<Login>(e =>
        {
            e.ToTable("Login", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        b.Entity<Role>(e =>
        {
            e.ToTable("Roles", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        b.Entity<AccountRole>(e =>
        {
            e.ToTable("AccountRoles", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("ID").ValueGeneratedNever();
            e.Property(x => x.RoleId).HasColumnName("RoleID");
            e.Property(x => x.AccountId).HasColumnName("AccountID");
        });

        b.Entity<ReviewerSupervisorClassAssignment>(e =>
        {
            e.ToTable("ReviewerSupervisorClassAssignment", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => new { x.AccountId, x.ClassId });
        });

        b.Entity<StudentExtension>(e =>
        {
            e.ToTable("StudentExtension", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.AccountId);
            e.Property(x => x.AccountId).ValueGeneratedNever();
        });

        b.Entity<TblClass>(e =>
        {
            e.ToTable("Tbl_Class", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        b.Entity<Status>(e =>
        {
            e.ToTable("Status", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        b.Entity<AbsenceRecord>(e =>
        {
            e.ToTable("AbsenceRecords", "dbo", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.LecturerId).HasColumnName("lectuerID");
            e.Property(x => x.SessionId).HasColumnName("SessionID");
        });

        b.Entity<Election>(e =>
        {
            e.ToTable("Election", "SUE");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.SchoolStage).HasMaxLength(30);
        });

        b.Entity<Phase>(e =>
        {
            e.ToTable("Phase", "SUE");
            e.HasKey(x => x.Id);
        });

        b.Entity<Candidate>(e =>
        {
            e.ToTable("Candidate", "SUE");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasMaxLength(15);
        });

        b.Entity<Vote>(e =>
        {
            e.ToTable("Vote", "SUE");
            e.HasKey(x => x.Id);
        });
    }
}
