using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Homes;

/// <summary>What is wrong with one cell. <see cref="Row"/> is the number a spreadsheet shows.</summary>
public sealed record ImportRowError(int Row, string Column, string Value, string Message);

public sealed record ImportPreviewRow(int Row, IReadOnlyList<string> Values);

/// <summary>The check of one file. With any error, <see cref="Count"/> is 0 and nothing can be saved.</summary>
public sealed record ImportCheck(
    string FileName, int Count, IReadOnlyList<string> Columns, IReadOnlyList<ImportPreviewRow> Preview, IReadOnlyList<ImportRowError> Errors);

public sealed record ExistingHome(string Address, string Zip, string Status);

// <!-- REPOWISE:START domain=homes -->
// Reads and checks a file of homes (038 US2, FR-006, FR-007). It uses HomeRules, so a row is refused
// for the same reasons, in the same words, as the form. It reports every problem, and returns homes
// only when there are none. Pure: the caller loads the existing homes and saves the result.
// <!-- REPOWISE:END -->
public static partial class HomeImport
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxHomes = 2000;
    private const int PreviewRows = 10;

    // Well over the template's nine, so a file with some extra columns still has each one named.
    private const int MaxColumns = 50;

    /// <summary>The template's columns, in its order, with the field each one fills.</summary>
    public static readonly IReadOnlyList<(string Name, string Field, bool Optional)> Columns =
    [
        ("Address", "address", false), ("City", "city", false), ("State", "state", false), ("ZIP", "zip", false),
        ("Owner", "ownerName", false), ("Second owner", "secondOwner", true), ("Owner email", "ownerEmail", true),
        ("Monthly dues", "monthlyDues", false), ("Due day", "dueDay", false),
    ];

    private static readonly string[] PreviewColumns = ["Address", "Owner", "Owner email", "Monthly dues", "Due day"];

    /// <summary>The bytes as text: UTF-8, or Windows-1252, which Excel writes for a plain "CSV".</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0)
            throw Refused("The file is empty.");
        if (bytes.Length > MaxBytes)
            throw Refused("The file is larger than 2 MB. Split it into smaller files.");
        // A spreadsheet or a zip that was only renamed, and UTF-16, all have zero bytes.
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            throw Refused("This isn't a CSV file. In your spreadsheet, save it as CSV and choose that file.");
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes);
        }
    }

    public static (ImportCheck Check, IReadOnlyList<HomeFields> Homes) Read(
        string fileName, string text, IReadOnlyCollection<ExistingHome> existing, string communityName)
    {
        List<CsvRow> rows;
        try
        {
            // Stops one past the limit, so a huge file isn't read to its end only to be refused.
            rows = Csv.Read(text).Where(r => !r.IsBlank).Take(MaxHomes + 2).ToList();
        }
        catch (FormatException ex)
        {
            throw Refused(ex.Message);
        }
        if (rows.Count == 0)
            throw Refused("The file is empty.");
        if (rows.Count == 1)
            throw Refused("The file has no homes. Fill in one row for each home under the column names.");
        if (rows.Count - 1 > MaxHomes)
            throw Refused($"The file has more than {MaxHomes:N0} homes. Import at most {MaxHomes:N0} at a time.");

        var header = rows[0];
        if (header.Cells.Count > MaxColumns)
            throw Refused("The first row must hold the template's column names.");
        var errors = HeaderErrors(header).ToList();
        if (errors.Count > 0)
            return (new ImportCheck(fileName, 0, PreviewColumns, [], errors), []);

        var at = Columns.ToDictionary(c => c.Field, c => IndexOf(header, c.Name));
        // First use of each address, so that a repeat can name it.
        var taken = new Dictionary<string, string>();
        foreach (var home in existing)
            taken.TryAdd(HomeRules.AddressKey(home.Address, home.Zip), home.Status == PropertyStatuses.Retired
                ? $"This is a retired home in {communityName}. Bring it back instead."
                : $"This is already a home in {communityName}.");

        var homes = new List<HomeFields>();
        var preview = new List<ImportPreviewRow>();
        foreach (var row in rows.Skip(1))
        {
            string Cell(string field) => at[field] is >= 0 and var i && i < row.Cells.Count ? row.Cells[i] : string.Empty;
            var home = HomeRules.Clean(new HomeFields
            {
                Address = Cell("address"), City = Cell("city"), State = Cell("state"), Zip = WithLeadingZero(Cell("zip")), OwnerName = Cell("ownerName"),
                SecondOwner = Cell("secondOwner"), OwnerEmail = Cell("ownerEmail"), MonthlyDues = Amount(Cell("monthlyDues")), DueDay = Day(Cell("dueDay")),
            });
            var problems = HomeRules.Check(home).ToDictionary(e => e.Field, e => e.Message);
            if (!problems.ContainsKey("address") && !problems.ContainsKey("zip")
                && !taken.TryAdd(HomeRules.AddressKey(home.Address!, home.Zip!), $"This address is also in row {row.Number}."))
                problems["address"] = taken[HomeRules.AddressKey(home.Address!, home.Zip!)];

            errors.AddRange(Columns.Where(c => problems.ContainsKey(c.Field))
                .Select(c => new ImportRowError(row.Number, c.Name, Shown(Cell(c.Field)), problems[c.Field])));
            if (row.Cells.Skip(header.Cells.Count).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) is { } extra)
                errors.Add(new ImportRowError(row.Number, "After the last column", Shown(extra),
                    "This row has more values than the file has columns. If a value has a comma in it, put it in quotation marks."));

            homes.Add(home);
            if (preview.Count < PreviewRows && errors.Count == 0)
                preview.Add(new ImportPreviewRow(row.Number,
                [
                    $"{home.Address}, {home.City}, {home.State} {home.Zip}", home.OwnerName!, string.IsNullOrEmpty(home.OwnerEmail) ? "No email" : home.OwnerEmail,
                    "$" + home.MonthlyDues!.Value.ToString("N2", CultureInfo.InvariantCulture), home.DueDay!.Value.ToString(CultureInfo.InvariantCulture),
                ]));
        }
        return errors.Count > 0
            ? (new ImportCheck(fileName, 0, PreviewColumns, [], errors), [])
            : (new ImportCheck(fileName, homes.Count, PreviewColumns, preview, []), homes);
    }

    /// <summary>The file can't be used at all. The message is for the person who chose it.</summary>
    internal static DomainException Refused(string message) => CompanyErrors.Validation(new CompanyErrors.FieldError("file", message));

    private static IEnumerable<ImportRowError> HeaderErrors(CsvRow header)
    {
        var names = header.Cells.Select(c => c.Trim()).ToList();
        foreach (var name in names.Where(n => n.Length > 0 && !Columns.Any(c => Same(c.Name, n))).Distinct())
            yield return new ImportRowError(header.Number, Shown(name), Shown(name), "This column isn't in the template. Remove it, or use the template's name for it.");
        foreach (var (name, _, optional) in Columns)
        {
            var count = names.Count(n => Same(n, name));
            if (count == 0 && !optional)
                yield return new ImportRowError(header.Number, name, string.Empty, "This column is missing.");
            else if (count > 1)
                yield return new ImportRowError(header.Number, name, name, $"This column is there {(count == 2 ? "twice" : $"{count} times")}. Keep one.");
        }
    }

    private static int IndexOf(CsvRow header, string name)
    {
        for (var i = 0; i < header.Cells.Count; i++)
            if (Same(header.Cells[i].Trim(), name)) return i;
        return -1;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// "$1,185.00" → 1185.00. Null, which the rules refuse, when it isn't an amount. A comma counts
    /// only between thousands, so "185,00" is refused rather than read as 18500.
    /// </summary>
    private static decimal? Amount(string text) =>
        AmountText().Match(text.Trim()) is { Success: true } m
        && decimal.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ? amount : null;

    private static int? Day(string text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var day) ? day : null;

    /// <summary>Spreadsheets drop the first zero of ZIP codes such as 02134.</summary>
    private static string WithLeadingZero(string zip) => FourOrEightDigits().IsMatch(zip.Trim()) ? "0" + zip.Trim() : zip;

    private static string Shown(string value) => value.Trim() is var v && v.Length > 100 ? v[..100] + "…" : v;

    [GeneratedRegex(@"^\$?\s*((?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]*)?)\z")] private static partial Regex AmountText();
    [GeneratedRegex(@"^[0-9]{4}([0-9]{4}|-[0-9]{4})?\z")] private static partial Regex FourOrEightDigits();
}
