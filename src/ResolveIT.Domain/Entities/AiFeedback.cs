using System.Text.Json.Serialization;

namespace ResolveIT.Domain.Entities;

/// <summary>What kind of AI text was rated. It says which table ResponseId belongs to.</summary>
public enum AiResponseType { Answer, Investigation }

[JsonConverter(typeof(JsonStringEnumConverter<AiFeedbackType>))]
public enum AiFeedbackType { Helpful, Unhelpful, IncorrectAnswer, MissingInformation, IncorrectCitation }

/// <summary>One user's opinion of one AI response. Rating it again replaces the earlier opinion.</summary>
public sealed class AiFeedback
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;
    /// <summary>The ID of an answer in a conversation, or of an investigation report.</summary>
    public Guid ResponseId { get; set; }
    public AiResponseType ResponseType { get; set; }
    public AiFeedbackType FeedbackType { get; set; }
    /// <summary>Stored after redaction, because administrators can read it.</summary>
    public string? Comments { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
