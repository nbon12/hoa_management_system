using System.Globalization;
using System.Text.RegularExpressions;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Balances;

/// <summary>A charge or a credit as entered. <see cref="Id"/> is made by the app, so sending it twice adds it once.</summary>
public sealed record AmountEntry
{
    public Guid Id { get; init; }
    public decimal? Amount { get; init; }
    public string? Description { get; init; }
    public string? Reason { get; init; }
}

public sealed record CheckEntry
{
    public Guid Id { get; init; }
    public decimal? Amount { get; init; }
    public string? CheckNumber { get; init; }
    /// <summary>yyyy-MM-dd, the community's date.</summary>
    public string? ReceivedOn { get; init; }
}

public sealed record UndoEntry
{
    public Guid Id { get; init; }
    public string? Reason { get; init; }
}

// <!-- REPOWISE:START domain=balances -->
// The field rules of a manual ledger entry (039 FR-009). Pure functions: nothing here reads the database.
// <!-- REPOWISE:END -->
public static partial class EntryRules
{
    public const decimal AmountMax = 100_000m;
    public const int DescriptionMax = 200;
    public const int ReasonMax = 500;
    public const int CheckNumberMax = 20;

    public static AmountEntry Clean(AmountEntry e) => e with { Description = Text(e.Description), Reason = Text(e.Reason) };
    public static CheckEntry Clean(CheckEntry e) => e with { CheckNumber = Text(e.CheckNumber), ReceivedOn = Text(e.ReceivedOn) };
    public static UndoEntry Clean(UndoEntry e) => e with { Reason = Text(e.Reason) };

    public static IEnumerable<CompanyErrors.FieldError> Check(AmountEntry e)
    {
        if (Id(e.Id) is { } id) yield return id;
        if (Amount(e.Amount) is { } amount) yield return amount;
        if (Required("description", e.Description, "Enter a description.", "Description", DescriptionMax) is { } description) yield return description;
        if (Required("reason", e.Reason, "Enter a reason.", "Reason", ReasonMax) is { } reason) yield return reason;
    }

    public static IEnumerable<CompanyErrors.FieldError> Check(CheckEntry e, DateOnly today)
    {
        if (Id(e.Id) is { } id) yield return id;
        if (Amount(e.Amount) is { } amount) yield return amount;
        if (Required("checkNumber", e.CheckNumber, "Enter the check number.", "Check number", CheckNumberMax) is { } number) yield return number;
        if (ReceivedOn(e) is not { } received) yield return new("receivedOn", "Enter the date you received it.");
        else if (received > today) yield return new("receivedOn", "The date received can't be in the future.");
        else if (received < today.AddYears(-1)) yield return new("receivedOn", "The date received must be within the last year.");
    }

    public static IEnumerable<CompanyErrors.FieldError> Check(UndoEntry e)
    {
        if (Id(e.Id) is { } id) yield return id;
        if (Required("reason", e.Reason, "Enter a reason.", "Reason", ReasonMax) is { } reason) yield return reason;
    }

    public static DateOnly? ReceivedOn(CheckEntry e) =>
        DateOnly.TryParseExact(e.ReceivedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static CompanyErrors.FieldError? Id(Guid id) => id == Guid.Empty ? new("id", "The entry needs an id.") : null;

    private static CompanyErrors.FieldError? Amount(decimal? amount) =>
        amount is > 0m and <= AmountMax && decimal.Round(amount.Value, 2) == amount ? null
            : new("amount", "Enter an amount from $0.01 to $100,000.00, such as 75.00.");

    private static CompanyErrors.FieldError? Required(string field, string? value, string missing, string label, int max) =>
        string.IsNullOrEmpty(value) ? new(field, missing)
        : value.Length > max ? new(field, $"{label} can be at most {max} characters.") : null;

    private static string? Text(string? value) => value is null ? null : SpaceOrControl().Replace(value, " ").Trim();

    [GeneratedRegex(@"[\s\p{Cc}\uFEFF]+")] private static partial Regex SpaceOrControl();
}
