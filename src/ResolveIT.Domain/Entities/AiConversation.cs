namespace ResolveIT.Domain.Entities;

/// <summary>A private conversation of one user with the knowledge assistant. Nobody else can open it, not even an administrator.</summary>
public sealed class AiConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    /// <summary>Set when the user was staff. The conversation is closed to them if they become an employee.</summary>
    public bool IsStaffOnly { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public ICollection<AiConversationMessage> Messages { get; set; } = new List<AiConversationMessage>();
}

public enum AiMessageRole { User, Assistant }

public sealed class AiConversationMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public AiMessageRole Role { get; set; }
    /// <summary>Questions are stored after redaction.</summary>
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    /// <summary>JSON for answers: the citations, and every source the answer was written from.</summary>
    public string? SourceMetadata { get; set; }
}
