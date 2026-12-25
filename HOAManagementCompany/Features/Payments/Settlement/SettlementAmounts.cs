namespace HOAManagementCompany.Features.Payments.Settlement;

/// <summary>
/// Settlement amount cross-check (018 FR-B5, research D-B4). The provider reports integer minor
/// units (cents); the server total is a decimal. Both are compared as integer minor units with
/// exact equality — no tolerance.
/// </summary>
public static class SettlementAmounts
{
    /// <summary>Converts a decimal major-unit amount to integer minor units, the same way intents are created.</summary>
    public static long ToMinorUnits(decimal amount) =>
        (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    /// <summary>Converts integer minor units back to the decimal form stored for operators.</summary>
    public static decimal FromMinorUnits(long minor) => minor / 100m;

    /// <summary>True only when the provider-reported minor units equal the expected total exactly.</summary>
    public static bool Matches(decimal expectedTotal, long providerMinorUnits) =>
        ToMinorUnits(expectedTotal) == providerMinorUnits;
}
