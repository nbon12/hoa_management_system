namespace HOAManagementCompany.Domain.Enums;

// 030 data-model.md: why an invitation was revoked.
public enum InvitationRevokeReason
{
    Manual,
    CommunityArchived,
    SenderLostAuthority,
    // A new invitation for the same target replaced this expired one (research R6).
    Superseded,
    // 038 FR-009a: a manager changed the owner email it was sent to.
    OwnerEmailChanged,
    // 038 FR-010.
    HomeRetired
}
