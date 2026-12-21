using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;

namespace KreisAdmission.Web.Infrastructure;

/// <summary>Builds a one-sheet Excel download from a table.</summary>
public static class Excel
{
    public static FileContentResult File(string title, string[] headers, IEnumerable<object?[]> rows, string fileName)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Sheet1");
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 13;
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(3, c + 1).Value = headers[c];
            ws.Cell(3, c + 1).Style.Font.Bold = true;
            ws.Cell(3, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EDF5");
        }
        var r = 4;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = ws.Cell(r, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case int i: cell.Value = i; break;
                    case long l: cell.Value = l; break;
                    case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd-mm-yyyy"; break;
                    case DateTime dt: cell.Value = dt; cell.Style.DateFormat.Format = "dd-mm-yyyy hh:mm"; break;
                    // Text is stored as text, so a value starting with "=" is never run as a formula.
                    default: cell.SetValue(row[c]!.ToString()); break;
                }
            }
            r++;
        }
        ws.SheetView.FreezeRows(3);
        if (r > 4) ws.Range(3, 1, r - 1, headers.Length).SetAutoFilter();
        ws.Columns().AdjustToContents(3, Math.Min(r, 500), 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new FileContentResult(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet") { FileDownloadName = fileName };
    }
}
