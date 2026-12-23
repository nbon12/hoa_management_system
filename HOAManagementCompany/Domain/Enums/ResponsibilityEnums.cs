namespace HOAManagementCompany.Domain.Enums;

// 036: who takes care of what. All stored as strings.

public enum ResponsibleParty
{
    /// <summary>The documents don't say.</summary>
    Unknown,

    /// <summary>An association. The item names which one, or leaves it open when the documents do.</summary>
    Community,
    Owner,
    City,
    Utility
}

public enum ResponsibilityConfidence
{
    /// <summary>The documents say so, and a board member checked it.</summary>
    Confirmed,

    /// <summary>The documents say so. Nobody has checked it yet.</summary>
    Documented,

    /// <summary>How it is done in practice. The documents don't settle it.</summary>
    Operational,

    /// <summary>The documents disagree. The notes say how.</summary>
    Conflict
}

public enum ResponsibilityStatus
{
    /// <summary>Waiting for a board member. Never used in an answer.</summary>
    Proposed,
    Accepted,

    /// <summary>Kept, so drafting doesn't propose it again.</summary>
    Rejected
}
