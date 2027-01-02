namespace HOAManagementCompany.Domain.Entities;

/// <summary>
/// 043 FR-003: whether one person wants one kind of email from one place. Without a row, the catalogue says what the
/// type starts with. Payment alerts aren't here: they belong to the home, on its <see cref="Owner"/>.
/// </summary>
public class NotificationChoice
{
    public string UserId { get; set; } = string.Empty;
    /// <summary>An id from <c>NotificationCatalogue</c>.</summary>
    public string Type { get; set; } = string.Empty;
    /// <summary>A community, or the management company. Not a foreign key, because it depends on the type.</summary>
    public Guid PlaceId { get; set; }
    public bool On { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ApplicationUser User { get; set; } = null!;
}
