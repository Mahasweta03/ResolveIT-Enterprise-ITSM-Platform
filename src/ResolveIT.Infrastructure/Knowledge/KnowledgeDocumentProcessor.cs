using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Knowledge;

public enum ProcessingOutcome { NothingQueued, Processed, RetryLater }

/// <summary>Runs queued document jobs: read the file, extract its text, store the chunks.</summary>
public sealed class KnowledgeDocumentProcessor(ResolveItDbContext db, IDocumentStorage storage, IAiServiceClient ai,
    ILogger<KnowledgeDocumentProcessor> logger)
{
    public const int MaxFailedAttempts = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ProcessingOutcome> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var job = await db.AIIndexingJobs.Include(item => item.Document)
            .Where(item => item.JobStatus == IndexingJobStatus.Queued)
            .OrderBy(item => item.CreatedAtUtc).FirstOrDefaultAsync(cancellationToken);
        if (job is null) return ProcessingOutcome.NothingQueued;

        job.JobStatus = IndexingJobStatus.Running;
        job.StartedAtUtc = DateTime.UtcNow;
        job.Document.ProcessingStatus = DocumentProcessingStatus.Processing;
        await db.SaveChangesAsync(cancellationToken);

        ExtractedDocument? extracted = null;
        var outcome = ProcessingOutcome.Processed;
        string? error = null;
        try
        {
            await using var file = storage.OpenRead(job.Document.StorageKey);
            extracted = await ai.ExtractDocumentAsync(file, job.Document.FileType, cancellationToken);
        }
        catch (FileNotFoundException exception)
        {
            logger.LogError(exception, "The stored file for document {DocumentId} is missing", job.DocumentId);
            error = "The stored file is missing. Delete this document and upload it again.";
        }
        catch (AiServiceException exception) when (exception.Failure == AiServiceFailure.DocumentRejected)
        {
            error = exception.UserMessage;
        }
        catch (AiServiceException exception)
        {
            // An outage is not the document's fault, so only timeouts and bad responses count as attempts.
            if (exception.Failure is AiServiceFailure.TimedOut or AiServiceFailure.InvalidResponse) job.FailedAttempts++;
            outcome = ProcessingOutcome.RetryLater;
            error = "The AI service could not process this document.";
        }

        // The document may have been deleted while it was being processed.
        if (!await db.AIIndexingJobs.AsNoTracking().AnyAsync(item => item.Id == job.Id, cancellationToken))
        {
            db.ChangeTracker.Clear();
            return outcome;
        }

        if (extracted is not null) await CompleteAsync(job, extracted, cancellationToken);
        else if (outcome == ProcessingOutcome.RetryLater && job.FailedAttempts < MaxFailedAttempts) Requeue(job);
        else Fail(job, error!);
        await db.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    /// <summary>Requeues jobs left running by a crash or restart. Only one processor may be active.</summary>
    public async Task RecoverInterruptedAsync(CancellationToken cancellationToken)
    {
        var jobs = await db.AIIndexingJobs.Include(job => job.Document)
            .Where(job => job.JobStatus == IndexingJobStatus.Running).ToListAsync(cancellationToken);
        foreach (var job in jobs)
        {
            // Counted, so a document that crashes the processor is not retried forever.
            if (++job.FailedAttempts < MaxFailedAttempts) Requeue(job);
            else Fail(job, "Processing was interrupted too many times.");
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task CompleteAsync(AiIndexingJob job, ExtractedDocument extracted, CancellationToken cancellationToken)
    {
        // Old chunks are replaced in the same save, so a failed reprocess keeps the previous text.
        db.DocumentChunks.RemoveRange(await db.DocumentChunks
            .Where(chunk => chunk.DocumentId == job.DocumentId).ToListAsync(cancellationToken));
        db.DocumentChunks.AddRange(extracted.Chunks.Select(chunk => new DocumentChunk
        {
            DocumentId = job.DocumentId,
            ChunkIndex = chunk.Index,
            ChunkText = chunk.Text,
            PageNumber = chunk.PageNumber,
            Metadata = JsonSerializer.Serialize(chunk.Metadata, Json)
        }));
        var now = DateTime.UtcNow;
        job.JobStatus = IndexingJobStatus.Completed;
        job.CompletedAtUtc = now;
        job.ErrorMessage = null;
        job.Document.ProcessingStatus = DocumentProcessingStatus.Completed;
        job.Document.ProcessingError = null;
        job.Document.ProcessedAtUtc = now;
        job.Document.PageCount = extracted.PageCount;
        job.Document.IndexingStatus = VectorIndexingStatus.Pending;
        job.Document.IndexingError = null;
        job.Document.IndexingAttempts = 0;
        job.Document.Metadata = JsonSerializer.Serialize(extracted.Metadata, Json);
    }

    private static void Requeue(AiIndexingJob job)
    {
        job.JobStatus = IndexingJobStatus.Queued;
        job.Document.ProcessingStatus = DocumentProcessingStatus.Queued;
    }

    private static void Fail(AiIndexingJob job, string error)
    {
        job.JobStatus = IndexingJobStatus.Failed;
        job.CompletedAtUtc = DateTime.UtcNow;
        job.ErrorMessage = error;
        job.Document.ProcessingStatus = DocumentProcessingStatus.Failed;
        job.Document.ProcessingError = error;
    }
}
