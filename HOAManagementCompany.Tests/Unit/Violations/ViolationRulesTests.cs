using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Violations;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Violations;

/// <summary>041 FR-002, FR-013: the field rules.</summary>
public class ViolationRulesTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);

    private static readonly ViolationInput Good = new(Guid.NewGuid(), Guid.NewGuid(), "Noise", "Title", "Rule", "Text", "2027-01-15");

    public static TheoryData<ViolationInput, string[]> Cases() => new()
    {
        { Good, [] },
        { Good with { Title = new string('a', 150), RuleCited = new string('a', 300), Description = new string('a', 2000) }, [] },
        { Good with { Title = new string('a', 151) }, ["title"] },
        { Good with { RuleCited = new string('a', 301) }, ["ruleCited"] },
        { Good with { Description = new string('a', 2001) }, ["description"] },
        { Good with { Title = " \0 ", RuleCited = "", Description = null }, ["title", "ruleCited", "description"] },
        { Good with { Category = "Parties" }, ["category"] },
        { Good with { Category = "0" }, ["category"] },
        { Good with { Category = "-1" }, ["category"] },
        { Good with { Category = "+3" }, ["category"] },
        { Good with { Category = "Landscape,Architectural" }, ["category"] },
        { Good with { Category = "noise" }, ["category"] },
        { Good with { Category = null }, ["category"] },
        { Good with { FixBy = "2027-01-14" }, ["fixBy"] },
        { Good with { FixBy = "2028-01-15" }, [] },
        { Good with { FixBy = "2028-01-16" }, ["fixBy"] },
        { Good with { FixBy = "01/20/2027" }, ["fixBy"] },
        { Good with { FixBy = null }, ["fixBy"] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void EachProblemIsNamedAtItsField(ViolationInput input, string[] fields) =>
        Assert.Equal(fields, ViolationRules.Check(ViolationRules.Clean(input), Today).Select(e => e.Field));

    [Fact]
    public void ATitleIsOneLine_AndATextKeepsItsLines()
    {
        var clean = ViolationRules.Clean(Good with { Title = " Fence\r\nneeds  repair\0 ", Description = " One\r\nTwo " });
        Assert.Equal(("Fence needs repair", "One\nTwo"), (clean.Title, clean.Description));
    }

    [Fact]
    public void KindsAreNamedAsInTheContract() =>
        Assert.Equal(["recorded", "message", "fixByChanged", "closed", "reopened", "replied"], Enum.GetValues<ViolationEventKind>().Select(ViolationRules.Name));
}
