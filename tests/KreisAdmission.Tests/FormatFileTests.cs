using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;

namespace KreisAdmission.Tests;

/// <summary>The blank formats offered for download load cleanly and can be allotted from.</summary>
public class FormatFileTests
{
    private static string Format(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "src", "KreisAdmission.Web", "wwwroot", "formats", name);
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException(name);
    }

    [Fact]
    public async Task The_three_formats_import_and_allot()
    {
        using var t = new TestDb();
        await using (var s = File.OpenRead(Format("1-seat-matrix-format.xlsx")))
        {
            var seats = SeatMatrixImport.Read(s, TestDb.Year);
            Assert.Empty(seats.Errors);
            Assert.Equal(10, seats.Seats.Count);
            await SeatMatrixImport.SaveAsync(t.Db, seats, TestDb.Year, "ho");
        }
        await using (var s = File.OpenRead(Format("2-kea-list-format.xlsx")))
        {
            var kea = KeaImport.Read(s, "2-kea-list-format.xlsx");
            await KeaImport.CheckAgainstDbAsync(t.Db, kea, TestDb.Year);
            Assert.Empty(kea.Errors);
            await KeaImport.SaveAsync(t.Db, kea, TestDb.Year, "ho", "kea.xlsx", t.Clock.Now.UtcDateTime);
        }
        await using (var s = File.OpenRead(Format("3-special-register-format.xlsx")))
        {
            var special = SpecialImport.Read(s, "3-special-register-format.xlsx");
            await SpecialImport.CheckAgainstDbAsync(t.Db, special, TestDb.Year);
            Assert.Empty(special.Errors);
            await SpecialImport.SaveAsync(t.Db, special, TestDb.Year, "ho", "special.xlsx", t.Clock.Now.UtcDateTime);
        }
        var preview = await new AllotmentRunner(t.Db, t.Clock).PreviewAsync(new RunRequest(TestDb.Year, RoundKind.State), TestDb.HeadOffice);
        Assert.NotEmpty(preview.Allotted);
    }
}
