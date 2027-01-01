using HOAManagementCompany.Features.Board.Homes;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Homes;

/// <summary>038 FR-002 to FR-004: the field rules the form and the import share.</summary>
public class HomeRulesTests
{
    private static readonly HomeFields Good = new()
    {
        Address = "12 Lantern Way", City = "Cary", State = "NC", Zip = "27513", OwnerName = "Maya Ortiz", MonthlyDues = 185m, DueDay = 1,
    };

    public static TheoryData<string, HomeFields> Bad => new()
    {
        { "address", Good with { Address = " " } },
        { "address", Good with { Address = new string('a', 201) } },
        { "city", Good with { City = null } },
        { "city", Good with { City = new string('a', 101) } },
        { "state", Good with { State = "North Carolina" } },
        { "state", Good with { State = "N1" } },
        { "zip", Good with { Zip = "2751" } },
        { "zip", Good with { Zip = "27513-12" } },
        { "ownerName", Good with { OwnerName = "" } },
        { "ownerName", Good with { OwnerName = new string('a', 201) } },
        { "secondOwner", Good with { SecondOwner = new string('a', 201) } },
        { "ownerEmail", Good with { OwnerEmail = "maya@" } },
        { "ownerEmail", Good with { OwnerEmail = "Maya <maya@example.com>" } },
        { "ownerEmail", Good with { OwnerEmail = new string('a', 250) + "@example.com" } },
        { "monthlyDues", Good with { MonthlyDues = null } },
        { "monthlyDues", Good with { MonthlyDues = -0.01m } },
        { "monthlyDues", Good with { MonthlyDues = 100_000.01m } },
        { "monthlyDues", Good with { MonthlyDues = 10.005m } },
        { "dueDay", Good with { DueDay = null } },
        { "dueDay", Good with { DueDay = 0 } },
        { "dueDay", Good with { DueDay = 29 } },
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void AWrongField_IsNamed_AndNothingElseIs(string field, HomeFields fields) =>
        Assert.Equal(field, Assert.Single(HomeRules.Check(HomeRules.Clean(fields))).Field);

    public static TheoryData<HomeFields> Fine => new()
    {
        Good,
        Good with { SecondOwner = "", OwnerEmail = "" },
        Good with { MonthlyDues = 0m, DueDay = 28 },
        Good with { MonthlyDues = 100_000m },
        Good with { State = "nc", Zip = "275131234" },
        Good with { OwnerName = "Cher" },
    };

    [Theory]
    [MemberData(nameof(Fine))]
    public void AGoodHome_HasNoProblem(HomeFields fields) => Assert.Empty(HomeRules.Check(HomeRules.Clean(fields)));

    [Fact]
    public void InAnEdit_AFieldThatWasntSent_IsntChecked_ButAnEmptyRequiredOneIs()
    {
        Assert.Empty(HomeRules.Check(new HomeFields(), edit: true));
        Assert.Equal(["address", "city", "state", "zip", "ownerName"],
            HomeRules.Check(new HomeFields { Address = "", City = "", State = "", Zip = "", OwnerName = "" }, edit: true).Select(e => e.Field));
    }

    [Theory]
    [InlineData("  12   Lantern\tWay ", "12 Lantern Way")]
    [InlineData("12 Lantern\u0000 Way", "12 Lantern Way")]
    [InlineData("\uFEFF12 Lantern Way", "12 Lantern Way")]
    [InlineData("𠮷田 Peña Ct", "𠮷田 Peña Ct")]
    public void Clean_TidiesSpacesAndControlCharacters(string typed, string expected) =>
        Assert.Equal(expected, HomeRules.Clean(Good with { Address = typed }).Address);

    [Theory]
    [InlineData("275131234", "27513-1234")]
    [InlineData("27513 1234", "27513-1234")]
    [InlineData("27513", "27513")]
    public void Clean_WritesNineDigitZipCodesOneWay(string typed, string expected) =>
        Assert.Equal(expected, HomeRules.Clean(Good with { Zip = typed }).Zip);

    [Theory]
    [InlineData("12 LANTERN way.", "27513-1234", true)]
    [InlineData("12,  Lantern Way", "27513", true)]
    [InlineData("12 Lantern Way", "27514", false)]
    [InlineData("1 2 Lantern Way", "27513", false)]
    [InlineData("12 Lantern Way #2", "27513", false)]
    public void AddressKey_IgnoresCaseSpacingAndPunctuation_ButNotTheZipCode(string address, string zip, bool same) =>
        Assert.Equal(same, HomeRules.AddressKey(address, zip) == HomeRules.AddressKey("12 Lantern Way", "27513"));

    [Theory]
    [InlineData("Maya Ortiz", "Maya", "Ortiz")]
    [InlineData("Theo and Ana Lindqvist", "Theo and Ana", "Lindqvist")]
    [InlineData("Juniper Holdings LLC", "Juniper Holdings", "LLC")]
    [InlineData("Cher", "Cher", "")]
    public void AnOwnersName_SplitAndJoined_IsWhatWasTyped(string typed, string first, string last)
    {
        Assert.Equal((first, last), HomeRules.SplitOwner(typed));
        Assert.Equal(typed, HomeRules.OwnerName(first, last));
    }

    [Fact]
    public void AccountNumbers_AreUnguessable()
    {
        var numbers = Enumerable.Range(0, 1000).Select(_ => HomeRules.NewAccountNumber()).ToList();
        Assert.Equal(1000, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.Matches("^H-[2-9B-Z]{8}$", n));
    }
}
