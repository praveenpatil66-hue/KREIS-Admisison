using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace KreisAdmission.Core.Import;

/// <summary>A table read from Excel or CSV: the header row found by required column names, then data rows.</summary>
public sealed class Sheet
{
    public required string Name { get; init; }
    public required IReadOnlyList<string> Headers { get; init; }
    /// <summary>Data rows; <c>RowNumber</c> is the row number in the file, for error messages.</summary>
    public required IReadOnlyList<SheetRow> Rows { get; init; }

    public int Col(string header, int occurrence = 1)
    {
        var seen = 0;
        for (var i = 0; i < Headers.Count; i++)
            if (Norm(Headers[i]) == Norm(header) && ++seen == occurrence) return i;
        return -1;
    }

    public static string Norm(string? s) =>
        string.Join(' ', (s ?? "").Replace('_', ' ').ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Reads every worksheet of an .xlsx workbook, locating the header row containing <paramref name="required"/>.</summary>
    public static Sheet? FromExcel(Stream stream, params string[] required)
    {
        using var wb = new XLWorkbook(stream);
        foreach (var ws in wb.Worksheets)
        {
            var sheet = FromWorksheet(ws, required);
            if (sheet is not null) return sheet;
        }
        return null;
    }

    public static Sheet? FromWorksheet(IXLWorksheet ws, params string[] required)
    {
        var used = ws.RangeUsed();
        if (used is null) return null;
        var lastRow = used.LastRow().RowNumber();
        var lastCol = used.LastColumn().ColumnNumber();
        for (var r = 1; r <= Math.Min(lastRow, 15); r++)
        {
            var headers = Enumerable.Range(1, lastCol).Select(c => ws.Cell(r, c).GetString().Trim()).ToList();
            var norm = headers.Select(Norm).ToHashSet();
            if (!required.All(h => norm.Contains(Norm(h)))) continue;
            var rows = new List<SheetRow>();
            for (var rr = r + 1; rr <= lastRow; rr++)
            {
                var cells = new string[lastCol];
                var any = false;
                for (var c = 1; c <= lastCol; c++)
                {
                    var cell = ws.Cell(rr, c);
                    var v = cell.DataType == XLDataType.Number
                        ? cell.GetDouble().ToString(CultureInfo.InvariantCulture)
                        : cell.GetString().Trim();
                    cells[c - 1] = v;
                    any |= v.Length > 0;
                }
                if (any) rows.Add(new SheetRow(rr, cells));
            }
            return new Sheet { Name = ws.Name, Headers = headers, Rows = rows };
        }
        return null;
    }

    /// <summary>Reads a CSV file (comma separated, double quotes for text containing commas).</summary>
    public static Sheet? FromCsv(Stream stream, params string[] required)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string[]>();
        string? line;
        while ((line = reader.ReadLine()) is not null) lines.Add(SplitCsv(line));
        for (var r = 0; r < Math.Min(lines.Count, 15); r++)
        {
            var norm = lines[r].Select(Norm).ToHashSet();
            if (!required.All(h => norm.Contains(Norm(h)))) continue;
            var headers = lines[r].Select(h => h.Trim()).ToList();
            var rows = lines.Skip(r + 1)
                .Select((cells, i) => new SheetRow(r + 2 + i, cells.Select(c => c.Trim()).ToArray()))
                .Where(x => x.Cells.Any(c => c.Length > 0))
                .ToList();
            return new Sheet { Name = "CSV", Headers = headers, Rows = rows };
        }
        return null;
    }

    private static string[] SplitCsv(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else sb.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { result.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        result.Add(sb.ToString());
        return result.ToArray();
    }
}

public sealed record SheetRow(int RowNumber, string[] Cells)
{
    public string this[int col] => col >= 0 && col < Cells.Length ? Cells[col] : "";

    public int? Int(int col) =>
        double.TryParse(this[col], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d == Math.Floor(d) ? (int)d : null;
}

public sealed record ImportError(int Row, string Message)
{
    public override string ToString() => Row > 0 ? $"Row {Row}: {Message}" : Message;
}
