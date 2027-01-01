namespace HOAManagementCompany.Domain.Entities;

/// <summary>A photo that came with a history entry. The image is in private storage and only the API serves it (041 FR-006).</summary>
public class ViolationPhoto
{
    public Guid Id { get; set; }
    public Guid ViolationId { get; set; }
    public Guid EventId { get; set; }

    /// <summary>Its place among the photos of the same entry.</summary>
    public int Position { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = string.Empty;

    public Violation Violation { get; set; } = null!;
    public ViolationEvent Event { get; set; } = null!;
}
