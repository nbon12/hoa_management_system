using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Homes;

/// <summary>What a person enters about a home. In an edit, null means "leave it as it is".</summary>
public record HomeFields
{
    public string? Address { get; init; }
    public string? City { get; init; }
    public string? State { get; init; }
    public string? Zip { get; init; }
    public string? OwnerName { get; init; }
    public string? SecondOwner { get; init; }
    public string? OwnerEmail { get; init; }
    public decimal? MonthlyDues { get; init; }
    public int? DueDay { get; init; }
}

// <!-- REPOWISE:START domain=homes -->
// The field rules of a home (038 FR-002 to FR-004), shared by the form and the import, so both refuse
// the same values with the same words. Pure functions: nothing here reads the database.
// <!-- REPOWISE:END -->
public static partial class HomeRules
{
    public const int AddressMax = 200;
    public const int CityMax = 100;
    public const int OwnerMax = 200;
    public const int EmailMax = 254;
    public const decimal DuesMax = 100_000m;
    public const int DueDayMax = 28;

    // Without 0/O, 1/I/L and vowels that spell words, so a number can be read out over the phone.
    private const string AccountAlphabet = "23456789BCDFGHJKMNPQRSTVWXYZ";

    /// <summary>Tidies the text and puts the state and ZIP code in one form. Doesn't check anything.</summary>
    public static HomeFields Clean(HomeFields f) => f with
    {
        Address = Text(f.Address),
        City = Text(f.City),
        State = Text(f.State)?.ToUpperInvariant(),
        Zip = Text(f.Zip) is { } zip && NineDigits().IsMatch(zip) ? $"{zip[..5]}-{zip[^4..]}" : Text(f.Zip),
        OwnerName = Text(f.OwnerName),
        SecondOwner = Text(f.SecondOwner),
        OwnerEmail = Text(f.OwnerEmail),
    };

    /// <summary>The problems with cleaned fields. With <paramref name="edit"/>, a null field isn't checked.</summary>
    public static IEnumerable<CompanyErrors.FieldError> Check(HomeFields f, bool edit = false)
    {
        if (Required(f.Address, edit, "Enter the street address.", AddressMax, "Street address") is { } address) yield return new("address", address);
        if (Required(f.City, edit, "Enter the city.", CityMax, "City") is { } city) yield return new("city", city);
        if (!(edit && f.State is null) && !TwoLetters().IsMatch(f.State ?? "")) yield return new("state", "Enter the two-letter state code, such as NC.");
        if (!(edit && f.Zip is null) && !ZipCode().IsMatch(f.Zip ?? "")) yield return new("zip", "ZIP code must be 5 or 9 digits.");
        if (Required(f.OwnerName, edit, "Enter the owner's name.", OwnerMax, "Owner") is { } owner) yield return new("ownerName", owner);
        if (f.SecondOwner is { Length: > OwnerMax }) yield return new("secondOwner", $"Second owner can be at most {OwnerMax} characters.");
        if (!string.IsNullOrEmpty(f.OwnerEmail) && !IsEmail(f.OwnerEmail)) yield return new("ownerEmail", "Enter a valid email address.");
        if (!(edit && f.MonthlyDues is null))
        {
            if (f.MonthlyDues is not { } dues) yield return new("monthlyDues", "Enter the monthly dues in dollars, such as 185.00.");
            else if (dues is < 0 or > DuesMax || decimal.Round(dues, 2) != dues)
                yield return new("monthlyDues", "Monthly dues must be $0.00 to $100,000.00, with at most two decimals.");
        }
        if (!(edit && f.DueDay is null) && f.DueDay is not (>= 1 and <= DueDayMax)) yield return new("dueDay", $"Due day must be 1 to {DueDayMax}.");
    }

    /// <summary>Two addresses with the same key are the same home: letter case, spacing and punctuation don't count (FR-004).</summary>
    public static string AddressKey(string address, string zip) =>
        $"{NotAlphanumeric().Replace(address.ToLowerInvariant(), " ").Trim()}|{(zip.Length > 5 ? zip[..5] : zip)}";

    /// <summary>Splits at the last space, so that <see cref="OwnerName"/> gives back what was typed.</summary>
    public static (string First, string Last) SplitOwner(string name)
    {
        var at = name.LastIndexOf(' ');
        return at < 0 ? (name, string.Empty) : (name[..at], name[(at + 1)..]);
    }

    public static string OwnerName(string first, string last) => $"{first} {last}".Trim();

    public static string NewAccountNumber() => "H-" + RandomNumberGenerator.GetString(AccountAlphabet, 8);

    /// <summary>A current home with its owner and a directory that shares nothing (FR-003). <paramref name="f"/> has passed <see cref="Check"/>.</summary>
    public static Domain.Entities.Property NewHome(Guid communityId, HomeFields f, DateTimeOffset now, DateOnly duesFrom)
    {
        var (first, last) = SplitOwner(f.OwnerName!);
        var id = Guid.NewGuid();
        return new Domain.Entities.Property
        {
            Id = id,
            CommunityId = communityId,
            AccountNumber = NewAccountNumber(),
            Address = f.Address!,
            City = f.City!,
            State = f.State!,
            Zip = f.Zip!,
            FiscalYear = now.Year,
            Status = PropertyStatuses.Active,
            MonthlyAssessment = f.MonthlyDues!.Value,
            AnnualAssessment = f.MonthlyDues.Value * 12,
            AssessmentDueDay = f.DueDay!.Value,
            DuesFrom = duesFrom,
            CreatedAt = now,
            Owner = new Owner
            {
                Id = Guid.NewGuid(), PropertyId = id, FirstName = first, LastName = last,
                OwnerName2 = NullIfEmpty(f.SecondOwner), Email = f.OwnerEmail ?? string.Empty, UpdatedAt = now,
            },
            DirectoryFields = new[] { ("name", "Full Name"), ("email", "Email"), ("phone", "Phone"), ("address", "Address") }
                .Select(x => new DirectoryField { Id = Guid.NewGuid(), PropertyId = id, FieldKey = x.Item1, Label = x.Item2, Shared = false })
                .ToList(),
        };
    }

    public static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string? Text(string? value) => value is null ? null : SpaceOrControl().Replace(value, " ").Trim();

    private static string? Required(string? value, bool edit, string missing, int max, string label) =>
        value is null && edit ? null
        : string.IsNullOrEmpty(value) ? missing
        : value.Length > max ? $"{label} can be at most {max} characters." : null;

    private static bool IsEmail(string value) =>
        value.Length <= EmailMax && MailAddress.TryCreate(value, out var parsed) && parsed.Address == value;

    // \uFEFF is the mark some programs put at the start of text.
    [GeneratedRegex(@"[\s\p{Cc}\uFEFF]+")] private static partial Regex SpaceOrControl();
    [GeneratedRegex(@"[^\p{L}\p{N}]+")] private static partial Regex NotAlphanumeric();
    [GeneratedRegex(@"^[A-Z]{2}\z")] private static partial Regex TwoLetters();
    [GeneratedRegex(@"^[0-9]{5}(-[0-9]{4})?\z")] private static partial Regex ZipCode();
    [GeneratedRegex(@"^[0-9]{5}[- ]?[0-9]{4}\z")] private static partial Regex NineDigits();
}
