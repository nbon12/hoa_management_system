using System.Text;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board.Homes;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Homes;

/// <summary>038 US2, FR-006 and FR-007: what the import reads, and what it refuses.</summary>
public class HomeImportTests
{
    private const string Header = "Address,City,State,ZIP,Owner,Second owner,Owner email,Monthly dues,Due day";
    private const string Row = "12 Lantern Way,Cary,NC,27513,Maya Ortiz,,maya@example.com,185.00,1";

    private static (ImportCheck Check, IReadOnlyList<HomeFields> Homes) Read(string text, params ExistingHome[] existing) =>
        HomeImport.Read("homes.csv", text, existing, "Willow Bend");

    private static string[] Errors(string text, params ExistingHome[] existing) =>
        Read(text, existing).Check.Errors.Select(e => $"{e.Row}|{e.Column}|{e.Value}|{e.Message}").ToArray();

    // ── Csv ──────────────────────────────────────────────────────────────────

    public static TheoryData<string, string[]> Texts => new()
    {
        { "a,b\r\nc,d\r\n", ["1:a|b", "2:c|d"] },
        { "a,b\nc,d", ["1:a|b", "2:c|d"] },
        { "a\rb", ["1:a", "2:b"] },
        { "a\n\n\nb", ["1:a", "2:", "3:", "4:b"] },
        { "\"3 Harbor Court, Unit B\",x", ["1:3 Harbor Court, Unit B|x"] },
        { "\"two\r\nlines\",x\ny", ["1:two\r\nlines|x", "2:y"] },
        { "\"say \"\"hi\"\"\", \"q\" ", ["1:say \"hi\"|q "] },
        { "5\" pipe,x", ["1:5\" pipe|x"] },
        { "a,,", ["1:a||"] },
        { "", [] },
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void Csv_ReadsCellsAndNumbersRowsAsASpreadsheetDoes(string text, string[] expected) =>
        Assert.Equal(expected, Csv.Read(text).Select(r => $"{r.Number}:{string.Join('|', r.Cells)}"));

    [Fact]
    public void Csv_RefusesAQuoteThatIsNeverClosed() =>
        Assert.Equal("Row 2 has a quotation mark that is never closed.", Assert.Throws<FormatException>(() => Csv.Read("a\n\"b\nc").ToList()).Message);

    // ── Files that can't be used ─────────────────────────────────────────────

    public static TheoryData<byte[], string> BadFiles => new()
    {
        { [], "empty" },
        { new byte[HomeImport.MaxBytes + 1], "larger than 2 MB" },
        { Encoding.Unicode.GetBytes(Header), "isn't a CSV" },
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public void Decode_RefusesWhatIsntACsv(byte[] bytes, string part) =>
        Assert.Contains(part, Assert.Throws<DomainException>(() => HomeImport.Decode(bytes)).Message);

    [Fact]
    public void Decode_ReadsUtf8_WithOrWithoutAMark_AndExcelsWesternEncoding()
    {
        const string text = "José – “12 Peña Ct”";
        Assert.Equal(text, HomeImport.Decode(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(text, HomeImport.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]));
        Assert.Equal(text, HomeImport.Decode(CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text)));
    }

    public static TheoryData<string, string> Unusable => new()
    {
        { "\n , \n", "The file is empty." },
        { Header + "\n,,,\n", "The file has no homes." },
        { Header + "\n\"12 Lantern", "Row 2 has a quotation mark that is never closed." },
        { Header + string.Concat(Enumerable.Repeat("\n" + Row, 2001)), "The file has more than 2,000 homes. Import at most 2,000 at a time." },
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public void Read_RefusesAFileItCantUse(string text, string message) =>
        Assert.StartsWith(message, Assert.Throws<DomainException>(() => Read(text)).Message);

    [Fact]
    public void Read_RefusesAFirstRowThatIsntColumnNames() =>
        Assert.Equal("The first row must hold the template's column names.",
            Assert.Throws<DomainException>(() => Read(string.Join(',', Enumerable.Range(1, 100_000)) + "\n" + Row)).Message);

    // ── Good files ───────────────────────────────────────────────────────────

    [Fact]
    public void AGoodFile_IsReadAndPreviewed()
    {
        var (check, homes) = Read($"{Header}\n{Row}\n\n\" 3 Harbor Court, Unit B\",Boston,ma,2134,Juniper Holdings LLC,Kim Novak,,\"$1,240.5\", 15 \n");

        Assert.Empty(check.Errors);
        Assert.Equal(2, check.Count);
        Assert.Equal(["Address", "Owner", "Owner email", "Monthly dues", "Due day"], check.Columns);
        Assert.Equal(["2:12 Lantern Way, Cary, NC 27513|Maya Ortiz|maya@example.com|$185.00|1", "4:3 Harbor Court, Unit B, Boston, MA 02134|Juniper Holdings LLC|No email|$1,240.50|15"],
            check.Preview.Select(p => $"{p.Row}:{string.Join('|', p.Values)}"));
        Assert.Equal(new HomeFields
        {
            Address = "3 Harbor Court, Unit B", City = "Boston", State = "MA", Zip = "02134", OwnerName = "Juniper Holdings LLC", SecondOwner = "Kim Novak",
            OwnerEmail = "", MonthlyDues = 1240.5m, DueDay = 15,
        }, homes[1]);
    }

    [Fact]
    public void Columns_MayBeInAnyOrderAndCase_AndOptionalOnesLeftOut()
    {
        var (check, homes) = Read("due DAY,Monthly Dues,owner,ZIP,State,city, ADDRESS \n1,0,Cher,021341234,MA,Boston,1 A St\n");

        Assert.Empty(check.Errors);
        Assert.Equal(("1 A St", "Cher", "02134-1234", 0m), (homes[0].Address, homes[0].OwnerName, homes[0].Zip, homes[0].MonthlyDues));
    }

    [Fact]
    public void ThePreview_HasTheFirstTenRows()
    {
        var (check, homes) = Read(Header + string.Concat(Enumerable.Range(1, 12).Select(n => $"\n{n} Elm St,Cary,NC,27513,Maya Ortiz,,,185,1")));
        Assert.Equal((12, 10, 12), (check.Count, check.Preview.Count, homes.Count));
    }

    // ── Files with mistakes ──────────────────────────────────────────────────

    [Theory]
    [InlineData("185", 185d)]
    [InlineData("$ 1,185.50 ", 1185.5)]
    [InlineData("12,345", 12345d)]
    [InlineData("185,00", null)]
    [InlineData("1,18", null)]
    [InlineData("1.185,00", null)]
    [InlineData("-5", null)]
    [InlineData("(5)", null)]
    public void AnAmount_IsReadOnlyWhenItsCommasSeparateThousands(string text, double? expected)
    {
        var (check, homes) = Read($"{Header}\n12 Lantern Way,Cary,NC,27513,Maya Ortiz,,,\"{text}\",1");
        if (expected is { } dues) Assert.Equal((decimal)dues, homes[0].MonthlyDues);
        else Assert.Equal("Enter the monthly dues in dollars, such as 185.00.", Assert.Single(check.Errors).Message);
    }

    public static TheoryData<string, string[]> BadHeaders => new()
    {
        { Header.Replace("Due day", "Due date"), ["1|Due date|Due date|This column isn't in the template. Remove it, or use the template's name for it.", "1|Due day||This column is missing."] },
        { Header + ",Owner", ["1|Owner|Owner|This column is there twice. Keep one."] },
        { Header + ",city,CITY", ["1|City|City|This column is there 3 times. Keep one."] },
        { Header + ",Phone,Phone", ["1|Phone|Phone|This column isn't in the template. Remove it, or use the template's name for it."] },
    };

    [Theory]
    [MemberData(nameof(BadHeaders))]
    public void AWrongColumn_IsNamed(string header, string[] expected) => Assert.Equal(expected, Errors($"{header}\n{Row}"));

    [Fact]
    public void EveryWrongCell_IsListed_ByRowAndColumn()
    {
        Assert.Equal(
        [
            "3|Due day|31|Due day must be 1 to 28.",
            "5|Address||Enter the street address.",
            "5|State|N.C.|Enter the two-letter state code, such as NC.",
            "5|ZIP|abc|ZIP code must be 5 or 9 digits.",
            "5|Owner email|maya@|Enter a valid email address.",
            "5|Monthly dues|lots|Enter the monthly dues in dollars, such as 185.00.",
            "6|Due day|1.5|Due day must be 1 to 28.",
        ], Errors($"{Header}\n{Row}\n14 Lantern Way,Cary,NC,27513,Maya Ortiz,,,185,31\n\n,Cary,N.C.,abc,Maya Ortiz,,maya@,lots,1\n16 Lantern Way,Cary,NC,27513,Maya Ortiz,,,185,1.5"));
    }

    [Fact]
    public void WithAnyError_ThereIsNothingToSave()
    {
        var (check, homes) = Read($"{Header}\n{Row}\n14 Lantern Way,Cary,NC,27513,Maya Ortiz,,,185,31");
        Assert.Equal((0, 0, 0), (check.Count, check.Preview.Count, homes.Count));
    }

    // US2-AS4
    [Fact]
    public void ARepeatedAddress_NamesTheRowOrTheHomeItRepeats()
    {
        var text = $"{Header}\n{Row}\n12 LANTERN way.,Cary,NC,27513-9999,Priya Raman,,,185,1\n5 Old Rd,Cary,NC,27513,Lee Novak,,,185,1\n6 Old Rd,Cary,NC,27513,Lee Novak,,,185,1";

        Assert.Equal(
        [
            "3|Address|12 LANTERN way.|This address is also in row 2.",
            "4|Address|5 Old Rd|This is already a home in Willow Bend.",
            "5|Address|6 Old Rd|This is a retired home in Willow Bend. Bring it back instead.",
        ], Errors(text, new ExistingHome("5 old rd", "27513", PropertyStatuses.Active), new ExistingHome("6 Old Rd", "27513", PropertyStatuses.Retired)));
    }

    [Fact]
    public void ARowWithMoreValuesThanColumns_IsAnError_UnlessTheyAreEmpty()
    {
        Assert.Equal(["2|After the last column|27513|This row has more values than the file has columns. If a value has a comma in it, put it in quotation marks."],
            Errors($"{Header}\n12 Lantern Way,Cary,NC,27513,Maya Ortiz,,,185,1,27513"));
        Assert.Empty(Errors($"{Header}\n{Row},,"));
    }

    [Fact]
    public void ALongValue_IsCutInTheMessage() =>
        Assert.Contains(new string('a', 100) + "…|", Errors($"{Header}\n{new string('a', 5000)},Cary,NC,27513,Maya Ortiz,,,185,1")[0]);
}
