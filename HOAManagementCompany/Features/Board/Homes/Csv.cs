using System.Text;

namespace HOAManagementCompany.Features.Board.Homes;

/// <summary>One row of a CSV. <see cref="Number"/> is what a spreadsheet shows, so blank rows are counted.</summary>
public sealed record CsvRow(int Number, IReadOnlyList<string> Cells)
{
    public bool IsBlank => Cells.All(string.IsNullOrWhiteSpace);
}

/// <summary>
/// Reads comma-separated text as RFC 4180 describes it: quoted cells may hold commas, line breaks and
/// doubled quotes. Everything is text. Throws <see cref="FormatException"/> when a quote is never closed.
/// </summary>
public static class Csv
{
    public static IEnumerable<CsvRow> Read(string text)
    {
        // `started` says the cell has text, so a quote inside it is an ordinary character (5" pipe).
        var (cells, cell, number, quoted, started) = (new List<string>(), new StringBuilder(), 1, false, false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
                continue;
            }
            switch (c)
            {
                case '"' when !started:
                    cell.Clear();
                    quoted = started = true;
                    break;
                case ',':
                    cells.Add(Take(cell));
                    started = false;
                    break;
                case '\r' or '\n':
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    cells.Add(Take(cell));
                    yield return new CsvRow(number++, cells);
                    cells = [];
                    started = false;
                    break;
                default:
                    cell.Append(c);
                    started |= !char.IsWhiteSpace(c);
                    break;
            }
        }
        if (quoted)
            throw new FormatException($"Row {number} has a quotation mark that is never closed.");
        if (cells.Count > 0 || cell.Length > 0)
        {
            cells.Add(Take(cell));
            yield return new CsvRow(number, cells);
        }
    }

    private static string Take(StringBuilder cell)
    {
        var value = cell.ToString();
        cell.Clear();
        return value;
    }
}
