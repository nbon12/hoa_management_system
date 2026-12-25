using System.Text.RegularExpressions;

namespace HOAManagementCompany.Features.Common;

/// <summary>
/// 019-C FR-C6: normalizes a user-typed phone number to E.164. Common punctuation (spaces, dashes,
/// dots, parentheses) is stripped; a bare 10-digit number is taken as North American (+1), and an
/// 11-digit number starting with 1 likewise. Anything else must already be E.164 (leading '+').
/// Returns null when the input cannot be read as an E.164 number.
/// </summary>
public static partial class PhoneNumbers
{
    [GeneratedRegex(@"^\+[1-9]\d{1,14}$")]
    private static partial Regex E164();

    [GeneratedRegex(@"[\s\-\.\(\)]")]
    private static partial Regex Punctuation();

    public static string? ToE164(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32)
            return null;

        var compact = Punctuation().Replace(input.Trim(), "");
        if (!compact.StartsWith('+'))
        {
            if (compact.Length == 10 && compact.All(char.IsAsciiDigit))
                compact = "+1" + compact;
            else if (compact.Length == 11 && compact[0] == '1' && compact.All(char.IsAsciiDigit))
                compact = "+" + compact;
            else
                return null;
        }

        return E164().IsMatch(compact) ? compact : null;
    }
}
