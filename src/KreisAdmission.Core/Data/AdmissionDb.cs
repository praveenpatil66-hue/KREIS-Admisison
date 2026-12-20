using KreisAdmission.Core.Domain;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Data;

public sealed class AdmissionDb(DbContextOptions<AdmissionDb> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<School> Schools => Set<School>();
    public DbSet<Seat> Seats => Set<Seat>();
    public DbSet<Round> Rounds => Set<Round>();
    public DbSet<Allotment> Allotments => Set<Allotment>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<Setting> Settings => Set<Setting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<School>(e =>
        {
            e.HasKey(s => s.Code);
            e.Property(s => s.Code).ValueGeneratedNever();
            e.Property(s => s.Name).HasMaxLength(200);
            e.Property(s => s.District).HasMaxLength(60);
            e.Property(s => s.Division).HasMaxLength(30);
            e.Property(s => s.Taluk).HasMaxLength(60);
            e.Property(s => s.SchoolCategory).HasMaxLength(4);
            e.Property(s => s.Scheme).HasMaxLength(20);
            e.Property(s => s.Type).HasMaxLength(10);
            e.Property(s => s.Phone).HasMaxLength(20);
            e.HasIndex(s => s.District);
            e.HasIndex(s => s.Division);
        });

        b.Entity<Seat>(e =>
        {
            e.Ignore(s => s.Code);
            e.Ignore(s => s.ReportCategory);
            e.Property(s => s.Year).HasMaxLength(9);
            e.Property(s => s.Category).HasMaxLength(2);
            e.Property(s => s.ScInternal).HasMaxLength(1);
            e.Property(s => s.Group).HasMaxLength(3);
            e.Property(s => s.OriginalGroup).HasMaxLength(3);
            e.Property(s => s.ConvertedBy).HasMaxLength(100);
            e.HasOne(s => s.School).WithMany(s => s.Seats).HasForeignKey(s => s.SchoolCode).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(s => new { s.Year, s.SchoolCode, s.MatrixNo }).IsUnique();
        });

        b.Entity<Round>(e =>
        {
            e.Property(r => r.Year).HasMaxLength(9);
            e.Property(r => r.Name).HasMaxLength(100);
            e.Property(r => r.ImportedBy).HasMaxLength(100);
            e.Property(r => r.SourceFile).HasMaxLength(260);
            e.HasIndex(r => new { r.Year, r.Number }).IsUnique();
        });

        b.Entity<Allotment>(e =>
        {
            e.Ignore(a => a.HoldsSeat);
            e.Property(a => a.Year).HasMaxLength(9);
            e.Property(a => a.AllotmentNo).HasMaxLength(40);
            e.Property(a => a.StudentName).HasMaxLength(150);
            e.Property(a => a.SubGroup).HasMaxLength(3);
            e.Property(a => a.SatsId).HasMaxLength(20);
            e.Property(a => a.ParentMobile).HasMaxLength(15);
            e.Property(a => a.Reason).HasMaxLength(300);
            e.Property(a => a.UpdatedBy).HasMaxLength(100);
            e.Property(a => a.Status).HasConversion<int>();
            e.HasOne(a => a.Round).WithMany().HasForeignKey(a => a.RoundId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Seat).WithMany(s => s.Allotments).HasForeignKey(a => a.SeatId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => new { a.Year, a.AllotmentNo }).IsUnique();
            e.HasIndex(a => a.SatsId);
            e.HasIndex(a => a.Status);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.Property(a => a.User).HasMaxLength(100);
            e.Property(a => a.Action).HasMaxLength(60);
            e.Property(a => a.Entity).HasMaxLength(40);
            e.Property(a => a.EntityId).HasMaxLength(40);
            e.HasIndex(a => a.At);
            e.HasIndex(a => a.SchoolCode);
        });

        b.Entity<Setting>(e =>
        {
            e.HasKey(s => s.Key);
            e.Property(s => s.Key).HasMaxLength(60);
            e.Property(s => s.Value).HasMaxLength(200);
        });

        b.Entity<AppUser>(e =>
        {
            e.Property(u => u.DisplayName).HasMaxLength(150);
            e.Property(u => u.Role).HasMaxLength(20);
            e.Property(u => u.District).HasMaxLength(60);
            e.Property(u => u.Division).HasMaxLength(30);
        });
    }
}
