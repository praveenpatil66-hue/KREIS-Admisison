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
    public DbSet<StudentFile> StudentFiles => Set<StudentFile>();
    public DbSet<AdmissionOtp> AdmissionOtps => Set<AdmissionOtp>();
    public DbSet<OtpRequest> OtpRequests => Set<OtpRequest>();
    public DbSet<ParentSms> ParentMessages => Set<ParentSms>();
    public DbSet<KeaStudent> KeaStudents => Set<KeaStudent>();
    public DbSet<SpecialApplication> SpecialApplications => Set<SpecialApplication>();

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
            e.Ignore(s => s.OriginalCode);
            e.Property(s => s.Year).HasMaxLength(9);
            e.Property(s => s.Category).HasMaxLength(2);
            e.Property(s => s.ScInternal).HasMaxLength(1);
            e.Property(s => s.Group).HasMaxLength(3);
            e.Property(s => s.OriginalGroup).HasMaxLength(3);
            e.Property(s => s.ConvertedBy).HasMaxLength(100);
            e.Property(s => s.OriginalCategory).HasMaxLength(2);
            e.Property(s => s.OriginalScInternal).HasMaxLength(1);
            e.Property(s => s.ExtraReason).HasMaxLength(300);
            e.HasOne(s => s.School).WithMany(s => s.Seats).HasForeignKey(s => s.SchoolCode).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(s => new { s.Year, s.SchoolCode, s.MatrixNo }).IsUnique();
        });

        b.Entity<Round>(e =>
        {
            e.Property(r => r.Year).HasMaxLength(9);
            e.Property(r => r.Name).HasMaxLength(100);
            e.Property(r => r.ImportedBy).HasMaxLength(100);
            e.Property(r => r.SourceFile).HasMaxLength(260);
            e.Property(r => r.Kind).HasConversion<int>();
            e.Property(r => r.District).HasMaxLength(60);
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
            e.Property(a => a.FatherName).HasMaxLength(150);
            e.Property(a => a.MotherName).HasMaxLength(150);
            e.Property(a => a.GuardianName).HasMaxLength(150);
            e.Property(a => a.GuardianMobile).HasMaxLength(15);
            e.Property(a => a.AddressLine).HasMaxLength(200);
            e.Property(a => a.Village).HasMaxLength(100);
            e.Property(a => a.Taluk).HasMaxLength(60);
            e.Property(a => a.AddressDistrict).HasMaxLength(60);
            e.Property(a => a.Pin).HasMaxLength(6);
            e.Property(a => a.CasteCertificateNo).HasMaxLength(40);
            e.Property(a => a.IncomeCertificateNo).HasMaxLength(40);
            e.Property(a => a.ConfirmedBy).HasMaxLength(20);
            e.Property(a => a.TcNumber).HasMaxLength(40);
            e.Property(a => a.WaitingNote).HasMaxLength(300);
            e.HasOne(a => a.KeaStudent).WithMany().HasForeignKey(a => a.KeaStudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => a.KeaStudentId);
            e.HasOne(a => a.SpecialApplication).WithMany().HasForeignKey(a => a.SpecialApplicationId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => a.SpecialApplicationId);
            e.HasOne(a => a.Round).WithMany().HasForeignKey(a => a.RoundId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Seat).WithMany(s => s.Allotments).HasForeignKey(a => a.SeatId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => new { a.Year, a.AllotmentNo }).IsUnique();
            e.HasIndex(a => a.SatsId);
            e.HasIndex(a => a.Status);
        });

        b.Entity<KeaStudent>(e =>
        {
            e.Ignore(k => k.ReportCategory);
            e.Ignore(k => k.SpecialGroups);
            e.Ignore(k => k.OptionList);
            e.Property(k => k.Year).HasMaxLength(9);
            e.Property(k => k.ApplicationNo).HasMaxLength(30);
            e.Property(k => k.Marks).HasPrecision(7, 2);
            e.Property(k => k.Name).HasMaxLength(150);
            e.Property(k => k.Category).HasMaxLength(2);
            e.Property(k => k.ScInternal).HasMaxLength(1);
            e.Property(k => k.SpecialClaim).HasMaxLength(40);
            e.Property(k => k.District).HasMaxLength(60);
            e.Property(k => k.Taluk).HasMaxLength(60);
            e.Property(k => k.ParentMobile).HasMaxLength(15);
            e.Property(k => k.Options).HasMaxLength(400);
            e.Property(k => k.LastReason).HasMaxLength(40);
            e.HasIndex(k => new { k.Year, k.ApplicationNo }).IsUnique();
            e.HasIndex(k => new { k.Year, k.District, k.Rank }).IsUnique();
            e.HasIndex(k => new { k.Year, k.District });
        });

        b.Entity<SpecialApplication>(e =>
        {
            e.Ignore(k => k.ReportCategory);
            e.Ignore(k => k.SpecialGroups);
            e.Ignore(k => k.OptionList);
            e.Property(k => k.Year).HasMaxLength(9);
            e.Property(k => k.ApplicationNo).HasMaxLength(30);
            e.Property(k => k.Name).HasMaxLength(150);
            e.Property(k => k.Category).HasMaxLength(2);
            e.Property(k => k.ScInternal).HasMaxLength(1);
            e.Property(k => k.Claims).HasMaxLength(40);
            e.Property(k => k.District).HasMaxLength(60);
            e.Property(k => k.Taluk).HasMaxLength(60);
            e.Property(k => k.ParentMobile).HasMaxLength(15);
            e.Property(k => k.Options).HasMaxLength(400);
            e.Property(k => k.KeaApplicationNo).HasMaxLength(30);
            e.Property(k => k.LastReason).HasMaxLength(40);
            e.HasIndex(k => new { k.Year, k.ApplicationNo }).IsUnique();
            e.HasIndex(k => new { k.Year, k.District });
        });

        b.Entity<StudentFile>(e =>
        {
            e.Property(f => f.Kind).HasConversion<int>();
            e.Property(f => f.FileName).HasMaxLength(200);
            e.Property(f => f.ContentType).HasMaxLength(50);
            e.Property(f => f.StoredName).HasMaxLength(200);
            e.Property(f => f.UploadedBy).HasMaxLength(100);
            e.HasOne(f => f.Allotment).WithMany(a => a.Files).HasForeignKey(f => f.AllotmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(f => new { f.AllotmentId, f.Kind }).IsUnique();
        });

        b.Entity<ParentSms>(e =>
        {
            e.ToTable("ParentMessages");
            e.Property(m => m.Kind).HasConversion<int>();
            e.Property(m => m.Status).HasConversion<int>();
            e.Property(m => m.Mobile).HasMaxLength(10);
            e.Property(m => m.Text).HasMaxLength(500);
            e.Property(m => m.Error).HasMaxLength(200);
            e.HasIndex(m => new { m.Status, m.LastTryAt });
            e.HasIndex(m => new { m.AllotmentId, m.Kind });
            e.HasOne(m => m.Allotment).WithMany().HasForeignKey(m => m.AllotmentId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AdmissionOtp>(e =>
        {
            e.Property(o => o.Source).HasConversion<int>();
            e.Property(o => o.CodeHash).HasMaxLength(64);
            e.Property(o => o.Salt).HasMaxLength(40);
            e.Property(o => o.SentTo).HasMaxLength(15);
            e.Property(o => o.CreatedBy).HasMaxLength(100);
            e.Property(o => o.Reason).HasMaxLength(300);
            e.HasOne<Allotment>().WithMany().HasForeignKey(o => o.AllotmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(o => o.AllotmentId);
        });

        b.Entity<OtpRequest>(e =>
        {
            e.Property(r => r.Status).HasConversion<int>();
            e.Property(r => r.RequestedBy).HasMaxLength(100);
            e.Property(r => r.IssuedBy).HasMaxLength(100);
            e.Property(r => r.Note).HasMaxLength(300);
            e.HasOne(r => r.Allotment).WithMany().HasForeignKey(r => r.AllotmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(r => r.Status);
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
