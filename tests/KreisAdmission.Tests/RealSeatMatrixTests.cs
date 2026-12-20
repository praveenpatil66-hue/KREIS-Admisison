using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;

namespace KreisAdmission.Tests;

/// <summary>
/// Checks the importer against the real KREIS seat matrix. The file is not in the repository;
/// set KREIS_SEAT_MATRIX to its path to run these checks, otherwise they pass without doing anything.
/// </summary>
public class RealSeatMatrixTests
{
    private static string? Path => Environment.GetEnvironmentVariable("KREIS_SEAT_MATRIX");

    [Fact]
    public void Final_2026_27_matrix_loads_without_errors_and_matches_published_totals()
    {
        if (Path is null || !File.Exists(Path)) return;
        using var s = File.OpenRead(Path);
        var file = SeatMatrixImport.Read(s, "2026-27");

        Assert.Empty(file.Errors);
        Assert.Equal(847, file.Schools.Count);
        Assert.Equal(43070, file.Seats.Count);
        Assert.Equal(21535, file.Seats.Count(x => x.Group == SeatCode.Regular));
        Assert.Equal(31, file.Schools.Select(x => x.District).Distinct().Count());
        // Special seats by group, as in the 2026-27 special category report.
        var byGroup = file.Seats.Where(x => x.Group != SeatCode.Regular).GroupBy(x => x.Group).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(2174, byGroup["A"]);
        Assert.Equal(4310, byGroup["B"]);
        Assert.Equal(6437, byGroup["C"]);
        Assert.Equal(4307, byGroup["D"]);
        Assert.Equal(4307, byGroup["E"]);
        // District seat totals from the districtwise abstract.
        var byDistrict = file.Seats.GroupBy(x => file.Schools.First(sc => sc.Code == x.SchoolCode).District).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(1480, byDistrict["BAGALKOTE"]);
        Assert.Equal(2870, byDistrict["BELAGAVI"]);
    }
}
