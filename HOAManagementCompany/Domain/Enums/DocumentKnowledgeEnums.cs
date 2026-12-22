namespace HOAManagementCompany.Domain.Enums;

/// <summary>Who may read a document (033 FR-001). Each level includes the people of the next one.</summary>
public enum DocumentVisibility
{
    /// <summary>Residents, and every board, manager and accountant role.</summary>
    Owner,

    /// <summary>Board Members, Community Managers and Company Administrators.</summary>
    Board,

    /// <summary>Community Managers and Company Administrators only.</summary>
    Manager
}

/// <summary>Whether a person has checked the converted text against the PDF.</summary>
public enum DocumentReviewStatus
{
    Draft,
    Reviewed
}

/// <summary>What kind of authority a document carries, highest first.</summary>
public enum DocumentAuthority
{
    Statute,
    Declaration,
    Articles,
    Bylaws,
    Rules,
    Resolution,
    Contract,
    Budget,
    Other
}

/// <summary>Where a document is in being turned into searchable pages. Pending and Converting are the work queue.</summary>
public enum DocumentConversionStatus
{
    /// <summary>Added before 033, or never asked for: not searchable, and not queued.</summary>
    NotRequested,
    Pending,
    Converting,
    Converted,
    Failed
}
