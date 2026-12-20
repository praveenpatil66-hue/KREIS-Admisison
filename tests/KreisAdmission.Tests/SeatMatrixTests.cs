using ClosedXML.Excel;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

public class SeatCodeTests
{
    [Theory]
    [InlineData("C1M_REG_L", "C1", null, 'M', "REG", 'L', "C1")]
    [InlineData("SCAF_REG_N", "SC", "A", 'F', "REG", 'N', "SC-A")]
    [InlineData("SCCMGL", null, null, ' ', "", ' ', null)] // 'G' was the old draft's regular marker; not valid in the final matrix
    [InlineData("STFEL", "ST", null, 'F', "E", 'L', "ST")]
    [InlineData("2BMAN", "2B", null, 'M', "A", 'N', "2B")]
    public void Parses_seat_matrix_codes(string text, string? cat, string? sc, char gender, string group, char loc, string? reportCat)
    {
        var ok = SeatCode.TryParse(text, out var c);
        Assert.Equal(cat is not null, ok);
        if (!ok) return;
        Assert.Equal((cat, sc, gender, group, loc), (c.Category, c.ScInternal, c.Gender, c.Group, c.Locality));
        Assert.Equal(reportCat, c.ReportCategory);
        Assert.Equal(text, c.ToString());
    }

    [Theory]
    [InlineData("SCF_REG_L")]   // SC must carry an internal reservation
    [InlineData("C1AM_REG_L")]  // only SC carries one
    [InlineData("C1MFL")]       // no special group F
    [InlineData("C1M_REG_X")]   // locality must be L or N
    [InlineData("")]
    public void Rejects_invalid_codes(string text) => Assert.False(SeatCode.TryParse(text, out _));

    [Fact]
    public void Converting_to_regular_keeps_category_gender_and_locality()
    {
        var c = SeatCode.Parse("SCBFEL").AsRegular();
        Assert.Equal("SCBF_REG_L", c.ToString());
    }

    [Fact]
    public void Every_district_maps_to_one_of_four_divisions()
    {
        Assert.Equal(31, Divisions.DistrictToDivision.Count);
        Assert.All(Divisions.DistrictToDivision.Values, v => Assert.Contains(v, Divisions.Names));
        Assert.Equal("YADGIRI", Divisions.NormaliseDistrict(" Yadagiri "));
    }

    [Fact]
    public void Special_group_targets_add_up_to_half_the_seats() =>
        Assert.Equal(50, Categories.GroupTargetPercent.Values.Sum());
}

public class SeatMatrixTests
{
    [Fact]
    public void Reads_schools_and_seats()
    {
        var file = SeatMatrixImport.Parse(TestDb.SeatSheet(TestDb.SampleSeats), TestDb.AbstractSheet(TestDb.SampleSchools), TestDb.Year);
        Assert.Empty(file.Errors);
        Assert.Equal(2, file.Schools.Count);
        Assert.Equal(8, file.Seats.Count);
        var s = file.Schools.Single(x => x.Code == 202);
        Assert.Equal(("MYSURU", "Mysuru", "GIRLS", "MDRS"), (s.District, s.Division, s.Type, s.Scheme));
    }

    [Fact]
    public void Reports_a_school_whose_seat_count_differs_from_the_abstract()
    {
        var schools = TestDb.SampleSchools.Select(s => s.Code == 101 ? s with { Total = 5 } : s);
        var file = SeatMatrixImport.Parse(TestDb.SeatSheet(TestDb.SampleSeats), TestDb.AbstractSheet(schools), TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("ABSTRACT says 5 seats but the seat sheet has 4"));
    }

    [Fact]
    public void Reports_unknown_district_bad_codes_and_seats_without_a_school()
    {
        var schools = TestDb.SampleSchools.Append((303, "ATLANTIS", "X", 0));
        var seats = TestDb.SampleSeats.Append((9, "C1M_REG_L", 999, "CO-EDU"));
        var sheet = TestDb.SeatSheet(seats);
        sheet.Rows[0].Cells[6] = "C1M_REG_Q";
        var file = SeatMatrixImport.Parse(sheet, TestDb.AbstractSheet(schools), TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("'ATLANTIS'"));
        Assert.Contains(file.Errors, e => e.Message.Contains("'C1M_REG_Q' is not valid"));
        Assert.Contains(file.Errors, e => e.Message.Contains("School 999 has seats but is not in the ABSTRACT sheet"));
    }

    [Fact]
    public void Reports_columns_that_disagree_with_the_code_and_boys_seats_in_girls_schools()
    {
        var seats = TestDb.SampleSeats.Select(s => s.No == 1 && s.School == 202 ? s with { Code = "C1M_REG_L" } : s).ToArray();
        var sheet = TestDb.SeatSheet(seats);
        sheet.Rows[1].Cells[3] = "M"; // gender column says M, code says F
        var file = SeatMatrixImport.Parse(sheet, TestDb.AbstractSheet(TestDb.SampleSchools), TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("Columns do not match seat code SCAF_REG_N"));
        Assert.Contains(file.Errors, e => e.Message.Contains("boys' seat in a girls school (202)"));
    }

    [Fact]
    public void Reads_an_xlsx_workbook_with_title_rows_above_the_headers()
    {
        using var wb = new XLWorkbook();
        Write(wb.AddWorksheet("Export Worksheet"), TestDb.SeatSheet(TestDb.SampleSeats));
        Write(wb.AddWorksheet("ABSTRACT"), TestDb.AbstractSheet(TestDb.SampleSchools));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        var file = SeatMatrixImport.Read(ms, TestDb.Year);
        Assert.Empty(file.Errors);
        Assert.Equal(8, file.Seats.Count);
    }

    private static void Write(IXLWorksheet ws, Sheet sheet)
    {
        ws.Cell(1, 1).Value = "KARNATAKA RESIDENTIAL EDUCATIONAL INSTITUTIONS SOCIETY, BENGALURU";
        ws.Cell(2, 1).Value = "ALL SCHOOLS SEAT MATRIX";
        for (var c = 0; c < sheet.Headers.Count; c++) ws.Cell(4, c + 1).Value = sheet.Headers[c];
        for (var r = 0; r < sheet.Rows.Count; r++)
            for (var c = 0; c < sheet.Headers.Count; c++)
            {
                var v = sheet.Rows[r][c];
                if (int.TryParse(v, out var n)) ws.Cell(r + 5, c + 1).Value = n; else ws.Cell(r + 5, c + 1).Value = v;
            }
    }

    [Fact]
    public async Task Saving_again_replaces_seats_but_keeps_schools_that_already_have_allotments()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("R1-1", "ANITHA", "F", 202, "C1F_REG_L", null));

        // A corrected matrix: school 101 loses a seat, school 202 changes, and a new school 303 appears.
        var seats = TestDb.SampleSeats.Where(s => !(s.School == 101 && s.No == 4))
            .Select(s => s.School == 202 && s.No == 4 ? s with { Code = "3BFDL" } : s)
            .Append((1, "STM_REG_L", 303, "CO-EDU")).ToArray();
        var schools = TestDb.SampleSchools.Select(s => s.Code == 101 ? s with { Total = 3 } : s).Append((303, "KODAGU", "NEW SCHOOL", 1));
        var file = SeatMatrixImport.Parse(TestDb.SeatSheet(seats), TestDb.AbstractSheet(schools), TestDb.Year);
        Assert.Empty(file.Errors);
        var result = await SeatMatrixImport.SaveAsync(t.Db, file, TestDb.Year, "ho");

        Assert.Equal(1, result.SchoolsAdded);
        Assert.Equal([202], result.SchoolsSkipped);
        Assert.Equal(3, await t.Db.Seats.CountAsync(s => s.SchoolCode == 101));
        Assert.Equal(1, await t.Db.Seats.CountAsync(s => s.SchoolCode == 303));
        Assert.Equal("D", (await t.Db.Seats.SingleAsync(s => s.SchoolCode == 202 && s.MatrixNo == 4)).Group);
        Assert.Equal('N', (await t.Db.Seats.SingleAsync(s => s.SchoolCode == 202 && s.MatrixNo == 4)).Locality); // unchanged
    }
}
