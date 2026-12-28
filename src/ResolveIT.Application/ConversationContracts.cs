namespace ResolveIT.Application;

/// <summary>CanUseWorkNotes says whether to offer the option. The API checks it again for every question.</summary>
public sealed record ConversationListResponse(IReadOnlyList<ConversationSummary> Items, bool CanUseWorkNotes);
/// <summary>The title is null when the user may no longer read the sources of the first answer.</summary>
public sealed record ConversationSummary(Guid Id, string? Title, DateTime UpdatedAtUtc);
public sealed record ConversationResponse(Guid Id, string? Title, DateTime UpdatedAtUtc, IReadOnlyList<ConversationMessage> Messages);

/// <summary>Role is User or Assistant. A hidden message has no text, because the user may no longer read one of the sources behind it.</summary>
public sealed record ConversationMessage(Guid Id, string Role, DateTime CreatedAtUtc, bool IsHidden, string? Text, AskResponse? Answer,
    AiFeedbackItem? Feedback);
