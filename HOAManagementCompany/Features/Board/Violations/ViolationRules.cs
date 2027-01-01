using System.Globalization;
using System.Linq.Expressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Violations;

// <!-- REPOWISE:START domain=violations -->
// The field rules of a violation (041 FR-002, FR-013) and what "overdue" and "owner says fixed" mean. The two
// signs are expressions, so that lists, counts and single records always agree. Pure: nothing reads the database.
// <!-- REPOWISE:END -->
public static class ViolationRules
{
    public const int TitleMax = 150;
    public const int RuleMax = 300;
    public const int TextMax = 2000;

    public static Expression<Func<Violation, bool>> IsOverdue(DateOnly today) => v => v.Status == ViolationStatus.Open && v.DueDate < today;

    /// <summary>The owner's latest reply says it is fixed, and no manager reopened the violation after it.</summary>
    public static readonly Expression<Func<Violation, bool>> OwnerSaysFixed = v => v.Status == ViolationStatus.Open
        && v.Events.Where(e => e.Kind == ViolationEventKind.Replied || e.Kind == ViolationEventKind.Reopened)
            .OrderByDescending(e => e.Number).Select(e => e.SaysFixed).FirstOrDefault() == true;

    public static ViolationInput Clean(ViolationInput i) => i with
    {
        Category = Text(i.Category), Title = Text(PostRules.Line(i.Title)), RuleCited = Text(PostRules.Line(i.RuleCited)), Description = Text(i.Description), FixBy = Text(i.FixBy),
    };

    /// <summary>The text without characters that the database can refuse. Null if nothing is left.</summary>
    public static string? Text(string? value) => PostRules.Text(value) is { Length: > 0 } text ? text : null;

    /// <summary>The problems with a cleaned new violation, apart from its home and photos.</summary>
    public static IEnumerable<CompanyErrors.FieldError> Check(ViolationInput i, DateOnly today)
    {
        if (ParseCategory(i.Category) is null) yield return new("category", "Choose a category.");
        if (Words("title", i.Title, TitleMax, "Enter a title.", "Title") is { } title) yield return title;
        if (Words("ruleCited", i.RuleCited, RuleMax, "Enter the rule.", "Rule cited") is { } rule) yield return rule;
        if (Words("description", i.Description, TextMax, "Say what you saw.", "What you saw") is { } text) yield return text;
        if (CheckFixBy(i.FixBy, today) is { } date) yield return date;
    }

    public static CompanyErrors.FieldError? Words(string field, string? value, int max, string missing, string label) =>
        value is null ? new(field, missing) : value.Length > max ? new(field, $"{label} can be at most {max:N0} characters.") : null;

    public static CompanyErrors.FieldError? CheckFixBy(string? value, DateOnly today) => ParseDay(value) switch
    {
        null => new("fixBy", "Choose a date."),
        { } day when day < today => new("fixBy", "Fix by must be today or later."),
        { } day when day > today.AddYears(1) => new("fixBy", "Fix by can be at most a year from today."),
        _ => null,
    };

    public static DateOnly? ParseDay(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    public static ViolationCategory? ParseCategory(string? value) =>
        // Not TryParse alone, which also takes numbers and several names at once.
        Enum.GetNames<ViolationCategory>().Contains(value) ? Enum.Parse<ViolationCategory>(value!) : null;

    /// <summary>"recorded", "fixByChanged", …, as the contract names them.</summary>
    public static string Name(ViolationEventKind kind) => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..];

    public static string Name(ViolationStatus status) => status == ViolationStatus.Open ? "open" : "closed";

    public static void Refuse(IEnumerable<CompanyErrors.FieldError> errors)
    {
        var problems = errors.ToArray();
        if (problems.Length > 0) throw CompanyErrors.Validation(problems);
    }
}
