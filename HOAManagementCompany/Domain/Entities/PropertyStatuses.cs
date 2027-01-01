namespace HOAManagementCompany.Domain.Entities;

/// <summary>The values of <see cref="Property.Status"/>. A retired home keeps its history and its residents (038 FR-010).</summary>
public static class PropertyStatuses
{
    public const string Active = "active";
    public const string Retired = "retired";
}
