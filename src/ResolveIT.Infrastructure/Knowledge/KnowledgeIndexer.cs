using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Knowledge;

/// <summary>Keeps the vector index in step with SQL Server, which is the source of truth.</summary>
public sealed class KnowledgeIndexer(ResolveItDbContext db, IAiServiceClient ai, ILogger<KnowledgeIndexer> logger)
{
    public const int MaxFailedAttempts = 3;

    /// <summary>Indexes one document that is new, reprocessed, or whose approval status changed.</summary>
    public async Task<ProcessingOutcome> IndexNextAsync(CancellationToken cancellationToken)
    {
        var document = await db.KnowledgeDocuments.Include(item => item.Category).Include(item => item.Department)
            .Where(item => item.ProcessedAtUtc != null && (item.IndexingStatus == VectorIndexingStatus.Pending ||
                (item.IndexingStatus == VectorIndexingStatus.Indexed && item.IndexedApprovalStatus != item.ApprovalStatus)))
            .OrderBy(item => item.ProcessedAtUtc).FirstOrDefaultAsync(cancellationToken);
        if (document is null) return ProcessingOutcome.NothingQueued;
        var chunks = await db.DocumentChunks.Where(chunk => chunk.DocumentId == document.Id)
            .OrderBy(chunk => chunk.ChunkIndex).ToListAsync(cancellationToken);

        // Kept separately: if an admin changes the status during the call, the two differ and the document is indexed again.
        var sentStatus = document.ApprovalStatus;
        IndexedDocument? indexed = null;
        var outcome = ProcessingOutcome.Processed;
        try
        {
            indexed = await ai.IndexDocumentAsync(document.Id, new IndexDocumentRequest(
                new(document.Title, document.FileType.ToString().ToLowerInvariant(), document.CategoryId,
                    document.Category.CategoryName, document.DepartmentId, document.Department?.Name,
                    sentStatus.ToString(), document.AccessLevel.ToString()),
                chunks.Select(chunk => new IndexChunk(chunk.Id, chunk.ChunkIndex, chunk.ChunkText, chunk.PageNumber)).ToList()),
                cancellationToken);
            var vectorIds = indexed.Vectors.ToDictionary(vector => vector.ChunkId, vector => vector.VectorId);
            if (vectorIds.Count != chunks.Count || !chunks.All(chunk => vectorIds.ContainsKey(chunk.Id)))
                throw new AiServiceException(AiServiceFailure.InvalidResponse);
            foreach (var chunk in chunks) chunk.VectorId = vectorIds[chunk.Id].ToString();
            document.IndexingStatus = VectorIndexingStatus.Indexed;
            document.IndexedApprovalStatus = sentStatus;
            document.EmbeddingModel = indexed.EmbeddingModel;
            document.IndexedAtUtc = DateTime.UtcNow;
            document.IndexingError = null;
            document.IndexingAttempts = 0;
        }
        catch (AiServiceException error)
        {
            var permanent = error.Failure == AiServiceFailure.DocumentRejected;
            // An outage is not the document's fault, so only timeouts and bad responses count as attempts.
            if (error.Failure is AiServiceFailure.TimedOut or AiServiceFailure.InvalidResponse)
                permanent = ++document.IndexingAttempts >= MaxFailedAttempts;
            document.IndexingStatus = permanent ? VectorIndexingStatus.Failed : VectorIndexingStatus.Pending;
            document.IndexingError = error.UserMessage ?? "The AI service could not index this document.";
            if (!permanent) outcome = ProcessingOutcome.RetryLater;
        }

        // Deleted during the call: the vectors were written after the delete request removed them.
        if (!await db.KnowledgeDocuments.AsNoTracking().AnyAsync(item => item.Id == document.Id, cancellationToken))
        {
            db.ChangeTracker.Clear();
            if (indexed is not null) await DeleteVectorsAsync(document.Id, cancellationToken);
            return outcome;
        }
        await db.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    /// <summary>
    /// Compares both stores. Removes vectors of deleted documents, and queues documents whose vectors
    /// are missing or were made with another embedding model.
    /// </summary>
    public async Task<bool> ReconcileAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Read the index first. A document is in SQL Server before it is indexed, so one missing below was deleted.
            var index = await ai.GetIndexSummaryAsync(cancellationToken);
            var documents = await db.KnowledgeDocuments
                .Select(item => new { Document = item, Chunks = item.Chunks.Count }).ToListAsync(cancellationToken);

            var records = await db.AIIndexedRecords.ToListAsync(cancellationToken);
            var known = documents.Select(item => item.Document.Id).Concat(records.Select(record => record.SourceId)).ToHashSet();
            var deleted = index.Documents.Keys.Union(index.OutdatedDocumentIds).Where(id => !known.Contains(id)).ToList();
            foreach (var id in deleted) await ai.DeleteIndexedDocumentAsync(id, cancellationToken);

            var stale = documents.Where(item => item.Document.IndexingStatus == VectorIndexingStatus.Indexed &&
                (item.Document.EmbeddingModel != index.EmbeddingModel ||
                 index.Documents.GetValueOrDefault(item.Document.Id) != item.Chunks)).ToList();
            foreach (var item in stale) item.Document.IndexingStatus = VectorIndexingStatus.Pending;
            var staleRecords = records.Where(record => record.EmbeddingModel != null && (record.EmbeddingModel != index.EmbeddingModel ||
                index.Documents.GetValueOrDefault(record.SourceId) != record.VectorCount)).ToList();
            foreach (var record in staleRecords) record.EmbeddingModel = null;
            await db.SaveChangesAsync(cancellationToken);
            if (deleted.Count + stale.Count + staleRecords.Count > 0)
                logger.LogInformation("Vector index check: removed {Deleted} deleted documents, queued {Stale} documents and {StaleRecords} tickets",
                    deleted.Count, stale.Count, staleRecords.Count);
            return true;
        }
        catch (AiServiceException error)
        {
            logger.LogWarning("Vector index check skipped: {Failure}", error.Failure);
            return false;
        }
    }

    /// <summary>Removes a deleted document's vectors now. If this fails, <see cref="ReconcileAsync"/> removes them later.</summary>
    public async Task DeleteVectorsAsync(Guid documentId, CancellationToken cancellationToken)
    {
        try { await ai.DeleteIndexedDocumentAsync(documentId, cancellationToken); }
        catch (AiServiceException error)
        {
            logger.LogWarning("Vectors of deleted document {DocumentId} will be removed later: {Failure}", documentId, error.Failure);
        }
    }
}
