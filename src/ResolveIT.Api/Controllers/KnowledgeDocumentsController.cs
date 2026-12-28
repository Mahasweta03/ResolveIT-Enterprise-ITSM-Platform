using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;

namespace ResolveIT.Api.Controllers;

public sealed class UploadKnowledgeDocumentRequest
{
    [Required] public IFormFile File { get; set; } = null!;
    [Required, StringLength(200, MinimumLength = 3)] public string Title { get; set; } = string.Empty;
    [Required] public Guid? CategoryId { get; set; }
    public Guid? DepartmentId { get; set; }
    [Required] public KnowledgeAccessLevel? AccessLevel { get; set; }
}

[ApiController]
[Route("api/knowledge/documents")]
[Authorize]
public sealed class KnowledgeDocumentsController(ResolveItDbContext db, KnowledgeAccessService access, IDocumentStorage storage,
    KnowledgeIndexer indexer, IAuditLogService audit, ILogger<KnowledgeDocumentsController> logger) : ControllerBase
{
    private const string AdminRoles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin;
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<ActionResult<PagedResult<KnowledgeDocumentItem>>> Get([FromQuery] string? search = null,
        [FromQuery] Guid? categoryId = null, [FromQuery] Guid? departmentId = null,
        [FromQuery] KnowledgeApprovalStatus? approvalStatus = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = access.ApplyReadScope(User, db.KnowledgeDocuments.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(document => document.Title.Contains(term) || document.FileName.Contains(term));
        }
        if (categoryId.HasValue) query = query.Where(document => document.CategoryId == categoryId);
        if (departmentId.HasValue) query = query.Where(document => document.DepartmentId == departmentId);
        if (approvalStatus.HasValue) query = query.Where(document => document.ApprovalStatus == approvalStatus);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(document => document.CreatedAtUtc).ThenBy(document => document.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(ToRow).ToListAsync(cancellationToken);
        return Ok(new PagedResult<KnowledgeDocumentItem>(rows.Select(ToItem).ToList(), total, page, pageSize));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = AdminRoles)]
    public async Task<ActionResult<KnowledgeDocumentDetails>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var query = db.KnowledgeDocuments.AsNoTracking().Where(document => document.Id == id);
        var row = await query.Select(ToRow).FirstOrDefaultAsync(cancellationToken);
        if (row is null) return NotFound();
        var extra = await query.Select(document => new
        {
            document.PageCount, document.Metadata, document.EmbeddingModel, document.IndexedAtUtc, document.ReviewedAtUtc, document.ReviewComment, document.ProcessedAtUtc,
            ReviewedBy = document.ReviewedBy == null ? null : document.ReviewedBy.DisplayName,
            Chunks = document.Chunks.Count, Embedded = document.Chunks.Count(chunk => chunk.VectorId != null)
        }).FirstAsync(cancellationToken);
        var jobs = await db.AIIndexingJobs.AsNoTracking().Where(job => job.DocumentId == id)
            .OrderByDescending(job => job.CreatedAtUtc).Take(10).ToListAsync(cancellationToken);
        return Ok(new KnowledgeDocumentDetails(ToItem(row), extra.PageCount, extra.Metadata, extra.ReviewedBy,
            extra.ReviewedAtUtc, extra.ReviewComment, extra.ProcessedAtUtc, extra.Chunks, extra.Embedded,
            extra.EmbeddingModel, extra.IndexedAtUtc,
            jobs.Select(job => new IndexingJobItem(job.Id, job.JobStatus.ToString(), job.CreatedAtUtc,
                job.StartedAtUtc, job.CompletedAtUtc, job.ErrorMessage)).ToList()));
    }

    [HttpGet("{id:guid}/chunks")]
    [AiFeature("Knowledge document text", "KnowledgeDocument")]
    [Authorize(Roles = AdminRoles)]
    public async Task<ActionResult<PagedResult<DocumentChunkItem>>> Chunks(Guid id, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        if (!await db.KnowledgeDocuments.AnyAsync(document => document.Id == id, cancellationToken)) return NotFound();
        var query = db.DocumentChunks.AsNoTracking().Where(chunk => chunk.DocumentId == id);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(chunk => chunk.ChunkIndex).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(chunk => new DocumentChunkItem(chunk.Id, chunk.ChunkIndex, chunk.ChunkText, chunk.PageNumber,
                chunk.Metadata, chunk.VectorId != null)).ToListAsync(cancellationToken);
        return Ok(new PagedResult<DocumentChunkItem>(items, total, page, pageSize));
    }

    [HttpGet("{id:guid}/file")]
    [AiFeature("Knowledge document file", "KnowledgeDocument")]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        // A document the user may not read looks the same as one that does not exist.
        var document = await access.ApplyReadScope(User, db.KnowledgeDocuments.AsNoTracking())
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (document is null) return NotFound();
        try
        {
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(storage.OpenRead(document.StorageKey), document.FileType switch
            {
                KnowledgeFileType.Pdf => "application/pdf",
                KnowledgeFileType.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                _ => "text/plain"
            }, document.FileName);
        }
        catch (FileNotFoundException error)
        {
            logger.LogError(error, "The stored file for document {DocumentId} is missing", id);
            return NotFound(new { message = "The stored file is missing." });
        }
    }

    [HttpPost]
    [Authorize(Roles = AdminRoles)]
    [RequestSizeLimit(DocumentFileValidator.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Upload([FromForm] UploadKnowledgeDocumentRequest request, CancellationToken cancellationToken)
    {
        var title = request.Title.Trim();
        if (title.Length < 3) return BadRequest(new { message = "Enter a title of at least 3 characters." });
        if (!Enum.IsDefined(request.AccessLevel!.Value)) return BadRequest(new { message = "Unknown access level." });
        if (request.AccessLevel == KnowledgeAccessLevel.DepartmentOnly && !request.DepartmentId.HasValue)
            return BadRequest(new { message = "Choose the department that can read this document." });
        if (request.File.Length > DocumentFileValidator.MaxBytes)
            return BadRequest(new { message = "The file is larger than 20 MB." });
        if (!await db.IncidentCategories.AnyAsync(item => item.CategoryId == request.CategoryId && item.IsActive, cancellationToken))
            return BadRequest(new { message = "The selected category does not exist or is inactive." });
        if (request.DepartmentId.HasValue &&
            !await db.Departments.AnyAsync(item => item.Id == request.DepartmentId && item.IsActive, cancellationToken))
            return BadRequest(new { message = "The selected department does not exist or is inactive." });

        using var buffer = new MemoryStream();
        await request.File.CopyToAsync(buffer, cancellationToken);
        var fileName = DocumentFileValidator.CleanFileName(request.File.FileName);
        if (!DocumentFileValidator.TryValidate(fileName, buffer.ToArray(), out var fileType, out var error))
            return BadRequest(new { message = error });

        buffer.Position = 0;
        var now = DateTime.UtcNow;
        var document = new KnowledgeDocument
        {
            Title = title, FileName = fileName, FileType = fileType, FileSize = buffer.Length,
            StorageKey = await storage.SaveAsync(buffer, cancellationToken),
            CategoryId = request.CategoryId!.Value, DepartmentId = request.DepartmentId, AccessLevel = request.AccessLevel.Value,
            UploadedByUserId = UserId, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        document.Jobs.Add(new AiIndexingJob { CreatedAtUtc = now, UpdatedAtUtc = now });
        db.KnowledgeDocuments.Add(document);
        audit.Record(UserId, "Knowledge document uploaded", "KnowledgeDocument", document.Id.ToString(),
            $"Title: {title}; access: {document.AccessLevel}", now);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch
        {
            storage.Delete(document.StorageKey);
            throw;
        }
        var row = await db.KnowledgeDocuments.AsNoTracking().Where(item => item.Id == document.Id).Select(ToRow)
            .FirstAsync(cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = document.Id }, ToItem(row));
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize(Roles = AdminRoles)]
    public async Task<IActionResult> ChangeStatus(Guid id, KnowledgeStatusRequest request, CancellationToken cancellationToken)
    {
        var document = await db.KnowledgeDocuments.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (document is null) return NotFound();
        var (from, to) = (document.ApprovalStatus, request.Status!.Value);
        var allowed = (from, to) is
            (KnowledgeApprovalStatus.Draft, KnowledgeApprovalStatus.PendingApproval) or
            (KnowledgeApprovalStatus.PendingApproval, KnowledgeApprovalStatus.Approved) or
            (KnowledgeApprovalStatus.PendingApproval, KnowledgeApprovalStatus.Rejected) or
            (KnowledgeApprovalStatus.Rejected, KnowledgeApprovalStatus.PendingApproval) or
            (KnowledgeApprovalStatus.Approved, KnowledgeApprovalStatus.Archived) or
            (KnowledgeApprovalStatus.Archived, KnowledgeApprovalStatus.PendingApproval);
        if (!allowed) return Conflict(new { message = $"A document cannot move from {from} to {to}." });
        if (to == KnowledgeApprovalStatus.Approved && document.ProcessingStatus != DocumentProcessingStatus.Completed)
            return Conflict(new { message = "The document can be approved once its text has been processed." });
        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (to == KnowledgeApprovalStatus.Rejected && comment is null)
            return BadRequest(new { message = "Give a reason for rejecting this document." });

        var now = DateTime.UtcNow;
        document.ApprovalStatus = to;
        document.UpdatedAtUtc = now;
        if (to is KnowledgeApprovalStatus.Approved or KnowledgeApprovalStatus.Rejected)
        {
            document.ReviewedByUserId = UserId;
            document.ReviewedAtUtc = now;
            document.ReviewComment = comment;
        }
        audit.Record(UserId, "Knowledge document status changed", "KnowledgeDocument", id.ToString(),
            $"From: {from}; to: {to}{(comment is null ? "" : $"; comment: {comment}")}", now);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/reprocess")]
    [Authorize(Roles = AdminRoles)]
    public async Task<IActionResult> Reprocess(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.KnowledgeDocuments.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (document is null) return NotFound();
        var busy = Conflict(new { message = "This document is already queued or being processed." });
        if (await db.AIIndexingJobs.AnyAsync(job => job.DocumentId == id &&
                (job.JobStatus == IndexingJobStatus.Queued || job.JobStatus == IndexingJobStatus.Running), cancellationToken))
            return busy;
        var now = DateTime.UtcNow;
        document.ProcessingStatus = DocumentProcessingStatus.Queued;
        document.ProcessingError = null;
        db.AIIndexingJobs.Add(new AiIndexingJob { DocumentId = id, CreatedAtUtc = now, UpdatedAtUtc = now });
        audit.Record(UserId, "Knowledge document reprocessed", "KnowledgeDocument", id.ToString(), null, now);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return busy; } // Two requests at once: the unique index allows only one active job.
        return Accepted();
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AdminRoles)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.KnowledgeDocuments.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (document is null) return NotFound();
        db.KnowledgeDocuments.Remove(document); // Chunks and jobs are removed by cascade.
        audit.Record(UserId, "Knowledge document deleted", "KnowledgeDocument", id.ToString(),
            $"Title: {document.Title}; status: {document.ApprovalStatus}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        try { storage.Delete(document.StorageKey); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogError(error, "Stored file {StorageKey} of deleted document {DocumentId} could not be removed",
                document.StorageKey, id);
        }
        // The document is already gone from SQL Server, so search cannot return it even if this fails.
        await indexer.DeleteVectorsAsync(id, cancellationToken);
        return NoContent();
    }

    private sealed record Row(KnowledgeDocument Document, string Category, string? Department, string UploadedBy);

    private static readonly Expression<Func<KnowledgeDocument, Row>> ToRow = document => new Row(document,
        document.Category.CategoryName, document.Department == null ? null : document.Department.Name, document.UploadedBy.DisplayName);

    private static VectorIndexingStatus IndexingStatus(KnowledgeDocument document) =>
        document.IndexingStatus == VectorIndexingStatus.Indexed && document.IndexedApprovalStatus != document.ApprovalStatus
            ? VectorIndexingStatus.Pending : document.IndexingStatus;

    private KnowledgeDocumentItem ToItem(Row row)
    {
        var isAdmin = IncidentAccessService.IsAdministrator(User);
        var document = row.Document;
        return new KnowledgeDocumentItem(document.Id, document.Title, document.FileName, document.FileType.ToString(),
            document.FileSize, document.CategoryId, row.Category, document.DepartmentId, row.Department,
            document.AccessLevel.ToString(), document.CreatedAtUtc, isAdmin ? row.UploadedBy : null,
            isAdmin ? document.ApprovalStatus.ToString() : null, isAdmin ? document.ProcessingStatus.ToString() : null,
            isAdmin ? document.ProcessingError : null, isAdmin ? IndexingStatus(document).ToString() : null,
            isAdmin ? document.IndexingError : null);
    }
}
