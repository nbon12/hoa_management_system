using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Posts;

// <!-- REPOWISE:START domain=posts -->
// The field rules of announcements and events (040 FR-002, FR-003). Pure functions: nothing here reads
// the database or the clock.
// <!-- REPOWISE:END -->
public static partial class PostRules
{
    public const int TitleMax = 150;
    public const int TextMax = 5000;
    public const int LocationMax = 200;

    public static AnnouncementInput Clean(AnnouncementInput p) => p with { Title = Line(p.Title), Body = Text(p.Body) };

    public static EventInput Clean(EventInput p) => p with { Title = Line(p.Title), Location = Line(p.Location), Description = Text(p.Description) };

    /// <summary>The problems with cleaned text. A draft needs only a title. Times are checked by <see cref="Times"/>.</summary>
    public static IEnumerable<CompanyErrors.FieldError> Check(AnnouncementInput p, bool draft)
    {
        foreach (var e in Common(p)) yield return e;
        if (!draft && p.Body!.Length == 0) yield return new("body", "Enter a message.");
        if (p.Body!.Length > TextMax) yield return new("body", "The message can be at most 5,000 characters.");
        if (!IsOneOf<AnnouncementCategory>(p.Category)) yield return new("category", "Choose a category.");
    }

    public static IEnumerable<CompanyErrors.FieldError> Check(EventInput p, bool draft)
    {
        foreach (var e in Common(p)) yield return e;
        if (!IsOneOf<EventCategory>(p.Category)) yield return new("category", "Choose a category.");
        if (!draft && p.Location!.Length == 0) yield return new("location", "Enter the place.");
        if (p.Location!.Length > LocationMax) yield return new("location", $"The place can be at most {LocationMax} characters.");
        if (p.Description!.Length > TextMax) yield return new("description", "The details can be at most 5,000 characters.");
    }

    private static IEnumerable<CompanyErrors.FieldError> Common(PostInput p)
    {
        if (p.Title!.Length == 0) yield return new("title", "Enter a title.");
        if (p.Title.Length > TitleMax) yield return new("title", $"The title can be at most {TitleMax} characters.");
        if (p.Publish is not (PublishChoice.Draft or PublishChoice.Now or PublishChoice.At))
            yield return new("publish", "Choose when residents should see it.");
    }

    /// <summary>
    /// The problems with the times of a post that isn't published yet (FR-003). <paramref name="startsAt"/>
    /// is an event's start, and null for an announcement.
    /// </summary>
    public static IEnumerable<CompanyErrors.FieldError> Times(string? choice, DateTimeOffset? publishAt, DateTimeOffset? startsAt, DateTimeOffset now)
    {
        if (choice != PublishChoice.At) yield break;
        if (publishAt is not { } at) yield return new("publishAt", "Enter a date and time. Times that a clock change skips don't exist.");
        else if (at <= now) yield return new("publishAt", "Choose a time in the future.");
        else if (at > now.AddYears(1)) yield return new("publishAt", "Choose a time within a year.");
        else if (at >= startsAt) yield return new("publishAt", "Residents must see the event before it starts.");
    }

    public static CompanyErrors.FieldError? Start(DateTimeOffset? startsAt, DateTimeOffset now) =>
        startsAt is not { } at ? new("startsAt", "Enter a date and time. Times that a clock change skips don't exist.")
        : at <= now ? new("startsAt", "The event must start in the future.")
        : null;

    // Names only: Enum.TryParse would also take numbers and lists.
    private static bool IsOneOf<T>(string? name) where T : struct, Enum => name is not null && Enum.GetNames<T>().Contains(name);

    /// <summary>One line of text: a title ends up in an email's subject.</summary>
    internal static string Line(string? value) => Spaces().Replace(Text(value), " ").Trim();

    /// <summary>Trims, uses one kind of line break and drops characters that no keyboard types and the database can refuse.</summary>
    internal static string Text(string? value) =>
        string.Concat((value ?? string.Empty).ReplaceLineEndings("\n").Where(c => c is '\n' or '\t' || !char.IsControl(c))).Trim();

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
