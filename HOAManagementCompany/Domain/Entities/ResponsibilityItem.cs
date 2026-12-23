using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

// <!-- REPOWISE:START domain=entities -->
// One row of the responsibility list (036): who maintains, pays for and insures one thing, with the pages
// that say so. Visibility works as on HoaDocument and is enforced by DocumentScope. Only Accepted rows
// answer questions, and only a board member can accept one.
// <!-- REPOWISE:END -->
public class ResponsibilityItem
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Community Community { get; set; } = null!;

    /// <summary>What it is about, such as "Roofs and siding".</summary>
    public string Item { get; set; } = string.Empty;

    /// <summary>Other words people use for it.</summary>
    public string[] Aliases { get; set; } = [];

    public ResponsibleParty Maintains { get; set; }
    public ResponsibleParty Pays { get; set; }
    public ResponsibleParty Insures { get; set; }

    /// <summary>Which association, when the party is Community. Null when the documents leave it open.</summary>
    public Guid? MaintainsCommunityId { get; set; }
    public Guid? PaysCommunityId { get; set; }
    public Guid? InsuresCommunityId { get; set; }
    public Community? MaintainsCommunity { get; set; }
    public Community? PaysCommunity { get; set; }
    public Community? InsuresCommunity { get; set; }

    public ResponsibilityConfidence Confidence { get; set; } = ResponsibilityConfidence.Documented;
    public string? Notes { get; set; }
    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.Board;
    public ResponsibilityStatus Status { get; set; } = ResponsibilityStatus.Proposed;

    /// <summary>True when the AI proposed it.</summary>
    public bool Drafted { get; set; }

    /// <summary>Raised by every change, so two people can't overwrite each other.</summary>
    public int Version { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedByUserId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecidedByUserId { get; set; }

    public ICollection<ResponsibilitySource> Sources { get; set; } = [];
}

/// <summary>A page that supports a <see cref="ResponsibilityItem"/>. Shown only to people who may read the document.</summary>
public class ResponsibilitySource
{
    public Guid Id { get; set; }
    public Guid ItemId { get; set; }
    public ResponsibilityItem Item { get; set; } = null!;
    public Guid DocumentId { get; set; }
    public HoaDocument Document { get; set; } = null!;
    public int PageNumber { get; set; }

    /// <summary>The section number as printed, such as "3.1".</summary>
    public string? Section { get; set; }

    /// <summary>A short quotation that was found on the page when the row was drafted.</summary>
    public string? Excerpt { get; set; }
}
