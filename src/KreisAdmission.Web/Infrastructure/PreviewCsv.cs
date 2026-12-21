using System.Text;
using KreisAdmission.Core.Allotting;
using KreisAdmission.Web.Pages.Admin;
using Microsoft.AspNetCore.Mvc;

namespace KreisAdmission.Web.Infrastructure;

/// <summary>An allotment preview as a spreadsheet (CSV, opens in Excel): every student, with the school or the reason.</summary>
public static class PreviewCsv
{
    public static FileContentResult File(RunPreview p, Text t, string name)
    {
        var sb = new StringBuilder(Csv.Line("RESULT", "KEA RANK", "APPLICATION NO", "STUDENT NAME", "GENDER", "CATEGORY", "SPECIAL CATEGORY CLAIMED",
            "SCHOOL CODE", "SCHOOL NAME", "SCHOOL DISTRICT", "SEAT", "OPTION", "OF OPTIONS", "MOVED FROM SCHOOL", "DISTRICT OF RESIDENCE", "TALUK", "REASON") + "\n");
        var rows = p.Allotted.Select(a => (a.Rank, Line: Csv.Line("ALLOTTED", a.Rank, a.ApplicationNo, a.Name, a.Gender, a.Category, a.SpecialClaim,
                a.School, a.SchoolName, a.SchoolDistrict, a.SeatCode, a.OptionNo, a.OptionCount, a.MovedFromSchool, "", "", "")))
            .Concat(p.Unallotted.Select(u => (u.Rank, Line: Csv.Line("NO SEAT", u.Rank, u.ApplicationNo, u.Name, u.Gender, u.Category, u.SpecialClaim,
                "", "", "", "", "", u.OptionCount, "", u.District, u.Taluk, t.Reason(u.Reason)))))
            .OrderBy(x => x.Rank ?? int.MaxValue);
        foreach (var r in rows) sb.AppendLine(r.Line);
        return Csv.File(sb, name);
    }
}
