namespace HOAManagementCompany.Domain.Enums;

/// <summary>How a portal chat question ended (035). Stored as text.</summary>
public enum DocumentChatOutcome
{
    /// <summary>Being answered, or the server stopped before it could say how it ended. Counts.</summary>
    Started,
    Answered,
    /// <summary>The person stopped it or left. Counts: the AI had already been asked.</summary>
    Stopped,
    /// <summary>The AI declined. Counts.</summary>
    Declined,
    /// <summary>It failed after the AI had done some work. Counts.</summary>
    Interrupted,
    /// <summary>The AI never answered anything. The only outcome that doesn't count toward the limits.</summary>
    Failed
}
