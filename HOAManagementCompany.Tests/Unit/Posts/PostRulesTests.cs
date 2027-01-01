using HOAManagementCompany.Features.Board.Posts;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Posts;

/// <summary>040 FR-002, FR-003, FR-008: field rules and community time.</summary>
public class PostRulesTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static AnnouncementInput News(string? title = "T", string? body = "B", string? category = "Board", string? publish = "now") =>
        PostRules.Clean(new AnnouncementInput { Title = title, Body = body, Category = category, Publish = publish });

    private static EventInput Event(string? title = "T", string? location = "L", string? description = null, string? category = "Social") =>
        PostRules.Clean(new EventInput { Title = title, Location = location, Description = description, Category = category, Publish = "now" });

    [Theory]
    [InlineData("  Pool \r\n opens\t today ", "Pool opens today")]
    [InlineData("Pool\0 opens", "Pool opens")]
    [InlineData(null, "")]
    public void ATitleIsOneCleanLine(string? typed, string expected) => Assert.Equal(expected, News(typed).Title);

    [Fact]
    public void AMessageKeepsItsLines() => Assert.Equal("One\n\nTwo", News(body: " One\r\n\r\nTwo\0 \n").Body);

    public static TheoryData<AnnouncementInput, bool, string[]> AnnouncementCases() => new()
    {
        { News(), false, [] },
        { News(new string('a', 150), new string('a', 5000)), false, [] },
        { News(new string('a', 151)), false, ["title"] },
        { News(""), true, ["title"] },
        { News(body: ""), false, ["body"] },
        { News(body: ""), true, [] },
        { News(body: new string('a', 5001)), true, ["body"] },
        { News(category: "Social"), false, ["category"] },
        { News(category: "0"), false, ["category"] },
        { News(category: null), true, ["category"] },
        { News(publish: null), false, ["publish"] },
    };

    [Theory]
    [MemberData(nameof(AnnouncementCases))]
    public void AnnouncementRules(AnnouncementInput input, bool draft, string[] problems) =>
        Assert.Equal(problems, PostRules.Check(input, draft).Select(e => e.Field));

    public static TheoryData<EventInput, bool, string[]> EventCases() => new()
    {
        { Event(), false, [] },
        { Event(location: ""), false, ["location"] },
        { Event(location: ""), true, [] },
        { Event(location: new string('a', 201)), false, ["location"] },
        { Event(description: new string('a', 5001)), false, ["description"] },
        { Event(title: "", category: "Emergencies"), false, ["title", "category"] },
    };

    [Theory]
    [MemberData(nameof(EventCases))]
    public void EventRules(EventInput input, bool draft, string[] problems) =>
        Assert.Equal(problems, PostRules.Check(input, draft).Select(e => e.Field));

    [Theory]
    [InlineData("now", null, null, true)]
    [InlineData("at", null, null, false)]
    [InlineData("at", 0, null, false)]
    [InlineData("at", 1, null, true)]
    [InlineData("at", 365 * 24 * 60, null, true)]
    [InlineData("at", 365 * 24 * 60 + 1, null, false)]
    [InlineData("at", 10, 11, true)]
    [InlineData("at", 10, 10, false)]
    public void PublishingTimes(string choice, int? minutes, int? startMinutes, bool fine)
    {
        DateTimeOffset? At(int? m) => m is { } n ? Now.AddMinutes(n) : null;
        Assert.Equal(fine, !PostRules.Times(choice, At(minutes), At(startMinutes), Now).Any());
    }

    [Theory]
    [InlineData("America/New_York", "2027-01-14T19:00", "2027-01-15T00:00:00Z")]
    [InlineData("America/New_York", "2027-07-14T19:00:00", "2027-07-14T23:00:00Z")]
    [InlineData("America/New_York", "2027-03-14T02:30", null)]                    // skipped when clocks go forward
    [InlineData("America/New_York", "2027-11-07T01:30", "2027-11-07T06:30:00Z")] // happens twice: standard time
    [InlineData("America/Phoenix", "2027-03-14T02:30", "2027-03-14T09:30:00Z")]
    [InlineData("America/New_York", "01/14/2027", null)]
    [InlineData("America/New_York", null, null)]
    public void CommunityTimeIsReadInItsZone(string zone, string? text, string? utc) =>
        Assert.Equal(utc is null ? null : DateTimeOffset.Parse(utc), new CommunityTime(zone).Parse(text));

    [Theory]
    [InlineData("America/New_York", "2027-01-15T00:00:00Z", "2027-01-14T19:00", "2027-01-14T05:00:00Z")]
    [InlineData("America/New_York", "2027-03-14T12:00:00Z", "2027-03-14T08:00", "2027-03-14T05:00:00Z")] // the day clocks go forward
    public void CommunityTimeIsWrittenInItsZone_AndKnowsWhenItsDayBegan(string zone, string utc, string text, string dayStart)
    {
        var time = new CommunityTime(zone);
        Assert.Equal(text, time.ToText(DateTimeOffset.Parse(utc)));
        Assert.Equal(DateTimeOffset.Parse(dayStart), time.StartOfDay(DateTimeOffset.Parse(utc)));
        Assert.Null(time.ToText(null));
    }

    [Theory]
    [InlineData("2027-11-01T04:30:00Z", "2027-11-08T05:00:00Z")] // 12:30 AM, clocks go back on the 7th
    [InlineData("2027-03-09T04:30:00Z", "2027-03-15T04:00:00Z")] // 11:30 PM on the 8th, clocks go forward on the 14th
    public void AWeekIsSevenCalendarDays_WhenClocksChange(string now, string end) =>
        Assert.Equal(DateTimeOffset.Parse(end), new CommunityTime("America/New_York").StartOfDay(DateTimeOffset.Parse(now), days: 7));
}
