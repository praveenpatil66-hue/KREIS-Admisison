using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

public sealed class FileStoreOptions
{
    /// <summary>Folder for photos and scans. Must be outside the website's wwwroot folder.</summary>
    public string Folder { get; set; } = "App_Data/uploads";
}

/// <summary>
/// Photos and scanned documents. Files are kept on disk under random names; the database keeps
/// who uploaded what. Only the school itself and head office can upload or open them.
/// </summary>
public sealed class StudentFiles(AdmissionDb db, TimeProvider clock, FileStoreOptions options)
{
    public const long PhotoLimit = 500 * 1024;
    public const long DocumentLimit = 2 * 1024 * 1024;

    public static readonly FileKind[] Documents =
        [FileKind.CasteCertificate, FileKind.IncomeCertificate, FileKind.SpecialCertificate, FileKind.TransferCertificate, FileKind.BirthCertificate];

    /// <summary>The documents a student is expected to have: caste only outside GM, special only on special seats.</summary>
    public static IEnumerable<FileKind> ExpectedDocuments(Seat seat) => Documents.Where(k => k switch
    {
        FileKind.CasteCertificate => seat.Category != "GM",
        FileKind.SpecialCertificate => seat.OriginalGroup != SeatCode.Regular && seat.Group != SeatCode.Regular,
        _ => true,
    });

    private static (string Type, string Ext)? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return ("image/jpeg", ".jpg");
        if (head.Length >= 8 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ("image/png", ".png");
        if (head.Length >= 5 && head[..5].SequenceEqual("%PDF-"u8)) return ("application/pdf", ".pdf");
        return null;
    }

    private static void RequireSchoolOrHeadOffice(AreaScope who)
    {
        if (!(who.IsSchool || who.IsHeadOffice))
            throw new AdmissionRuleException("Only the school or head office can upload or open a student's documents.");
    }

    private async Task<Allotment> LoadAsync(int allotmentId, AreaScope who) =>
        await who.Allotments(db.Allotments).Include(a => a.Seat)
            .FirstOrDefaultAsync(a => a.Id == allotmentId)
        ?? throw new AdmissionRuleException("Student not found.");

    public async Task<StudentFile> SaveAsync(int allotmentId, FileKind kind, Stream content, string fileName, AreaScope who)
    {
        RequireSchoolOrHeadOffice(who);
        var a = await LoadAsync(allotmentId, who);
        if (a.Status is not (AllotmentStatus.Allotted or AllotmentStatus.Admitted))
            throw new AdmissionRuleException("Files can be added only for a student who is waiting or admitted.");

        var limit = kind == FileKind.Photo ? PhotoLimit : DocumentLimit;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > limit)
                throw new AdmissionRuleException(kind == FileKind.Photo
                    ? "The photo is larger than 500 KB. Take or save it at a smaller size."
                    : "The file is larger than 2 MB. Scan it at a lower resolution.");
        }
        if (buffer.Length == 0) throw new AdmissionRuleException("The file is empty.");
        var type = Sniff(buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 16)));
        if (type is null || (kind == FileKind.Photo && type.Value.Type == "application/pdf"))
            throw new AdmissionRuleException(kind == FileKind.Photo
                ? "The photo must be a JPG or PNG image."
                : "The file must be a PDF, JPG or PNG.");

        var relative = Path.Combine(a.Year, a.Seat!.SchoolCode.ToString(), Guid.NewGuid().ToString("N") + type.Value.Ext);
        var full = Path.Combine(options.Folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, buffer.ToArray());

        var now = clock.GetUtcNow().UtcDateTime;
        var existing = await db.StudentFiles.FirstOrDefaultAsync(f => f.AllotmentId == a.Id && f.Kind == kind);
        var oldPath = existing is null ? null : Path.Combine(options.Folder, existing.StoredName);
        var record = existing ?? new StudentFile { AllotmentId = a.Id, Kind = kind };
        record.FileName = Path.GetFileName(fileName ?? "").Trim() is { Length: > 0 } n ? (n.Length > 200 ? n[^200..] : n) : kind + type.Value.Ext;
        record.ContentType = type.Value.Type;
        record.Size = buffer.Length;
        record.StoredName = relative;
        record.UploadedAt = now;
        record.UploadedBy = who.UserName;
        if (existing is null) db.StudentFiles.Add(record);
        db.Audit.Add(new AuditEntry
        {
            At = now, User = who.UserName, Action = existing is null ? "FileUploaded" : "FileReplaced", Entity = "Allotment",
            EntityId = a.AllotmentNo, SchoolCode = a.Seat.SchoolCode, Details = $"{kind}: {record.FileName} ({record.Size / 1024} KB)",
        });
        await db.SaveChangesAsync();
        if (oldPath is not null && File.Exists(oldPath)) File.Delete(oldPath);
        return record;
    }

    /// <summary>Opens a file for the school itself or head office, and logs that it was opened.</summary>
    public async Task<(StudentFile File, Stream Content)?> OpenAsync(int allotmentId, FileKind kind, AreaScope who, bool log = true)
    {
        RequireSchoolOrHeadOffice(who);
        var a = await LoadAsync(allotmentId, who);
        var f = await db.StudentFiles.FirstOrDefaultAsync(x => x.AllotmentId == a.Id && x.Kind == kind);
        if (f is null) return null;
        var full = Path.Combine(options.Folder, f.StoredName);
        if (!File.Exists(full)) return null;
        if (log)
        {
            db.Audit.Add(new AuditEntry
            {
                At = clock.GetUtcNow().UtcDateTime, User = who.UserName, Action = "FileOpened", Entity = "Allotment",
                EntityId = a.AllotmentNo, SchoolCode = a.Seat!.SchoolCode, Details = kind.ToString(),
            });
            await db.SaveChangesAsync();
        }
        return (f, File.OpenRead(full));
    }
}
