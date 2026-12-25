using ResolveIT.Domain.Common;

namespace ResolveIT.Domain.Entities;

public sealed class IncidentAttachment : BaseEntity
{
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long FileSize { get; set; }
    public string UploadedByUserId { get; set; } = string.Empty;
    public byte[] Content { get; set; } = Array.Empty<byte>();
}
