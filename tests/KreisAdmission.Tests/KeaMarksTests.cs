using KreisAdmission.Core.Import;

namespace KreisAdmission.Tests;

/// <summary>KEA sends marks without ranks: the website ranks each district's children by marks.</summary>
public class KeaMarksTests
{
    private static Sheet Marks(params (string No, string Marks, string Dob, string District, string Rank)[] rows) => new()
    {
        Name = "kea",
        Headers = ["APPLICATION NO", "RANK", "MARKS", "STUDENT NAME", "GENDER", "CATEGORY", "DISTRICT", "TALUK", "DATE OF BIRTH", "OPTION 1"],
        Rows = rows.Select((r, i) => new SheetRow(i + 2, [r.No, r.Rank, r.Marks, "CHILD " + r.No, "F", "2A", r.District, "MUDHOL", r.Dob, "202"])).ToList(),
    };

    [Fact]
    public void Ranks_are_worked_out_from_marks_in_each_district()
    {
        var f = KeaImport.Parse(Marks(
            ("K1", "70", "01-01-2016", "BAGALKOTE", ""),
            ("K2", "92.5", "01-01-2016", "BAGALKOTE", ""),
            ("K3", "85", "01-01-2016", "MYSURU", ""),
            ("K4", "60", "01-01-2016", "MYSURU", "")));
        Assert.Empty(f.Errors);
        Assert.True(f.RankedByMarks);
        var rank = f.Rows.ToDictionary(r => r.ApplicationNo, r => r.Rank);
        Assert.Equal(1, rank["K2"]);   // highest marks in Bagalkote
        Assert.Equal(2, rank["K1"]);
        Assert.Equal(1, rank["K3"]);   // Mysuru ranks start again at 1
        Assert.Equal(2, rank["K4"]);
        Assert.Equal(0, f.Tied);
    }

    [Fact]
    public void Equal_marks_older_child_first_then_lower_application_number()
    {
        var f = KeaImport.Parse(Marks(
            ("K10", "80", "05-05-2016", "BAGALKOTE", ""),
            ("K9", "80", "05-05-2016", "BAGALKOTE", ""),
            ("K11", "80", "01-02-2016", "BAGALKOTE", ""),   // oldest
            ("K12", "95", "01-01-2017", "BAGALKOTE", "")));
        Assert.Empty(f.Errors);
        Assert.Equal(["K12", "K11", "K9", "K10"], f.Rows.OrderBy(r => r.Rank).Select(r => r.ApplicationNo));
        Assert.Equal(3, f.Tied);
    }

    [Fact]
    public void Ranks_given_by_KEA_are_used_and_a_half_ranked_file_is_refused()
    {
        var ranked = KeaImport.Parse(Marks(("K1", "50", "", "BAGALKOTE", "2"), ("K2", "90", "", "BAGALKOTE", "1")));
        Assert.Empty(ranked.Errors);
        Assert.False(ranked.RankedByMarks);
        Assert.Equal(2, ranked.Rows.Single(r => r.ApplicationNo == "K1").Rank);

        var half = KeaImport.Parse(Marks(("K1", "50", "", "BAGALKOTE", "1"), ("K2", "90", "", "BAGALKOTE", "")));
        Assert.Contains("1 of 2 rows have a rank", Assert.Single(half.Errors).Message);

        var noMarks = KeaImport.Parse(Marks(("K1", "", "", "BAGALKOTE", ""), ("K2", "90", "", "BAGALKOTE", "")));
        Assert.Contains("marks are missing", Assert.Single(noMarks.Errors).Message);
    }
}
