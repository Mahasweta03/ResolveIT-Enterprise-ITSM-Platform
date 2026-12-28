using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Infrastructure.Knowledge;

/// <summary>Keeps finished incidents and approved problems in the vector database. Only redacted text is sent.</summary>
public sealed class RecordIndexer(ResolveItDbContext db, IAiServiceClient ai, RedactionService redaction, IAuditLogService audit,
    IConfiguration configuration, ILogger<RecordIndexer> logger)
{
    public const int MaxFailedAttempts = 3;
    private readonly bool _enabled = configuration.GetValue("KnowledgeBase:IndexTickets", true);

    /// <summary>Removes one record that may no longer be used, or indexes one that is new or changed.</summary>
    public async Task<ProcessingOutcome> IndexNextAsync(CancellationToken cancellationToken)
    {
        var incidents = db.Incidents.Where(AiRecordRules.UsableIncident).Where(_ => _enabled);
        var problems = db.ProblemRecords.Where(AiRecordRules.UsableProblem).Where(_ => _enabled);
        try
        {
            // Reopened, deleted, no longer approved, or switched off.
            var unusable = await db.AIIndexedRecords.FirstOrDefaultAsync(record =>
                !incidents.Any(item => item.Id == record.SourceId) && !problems.Any(item => item.Id == record.SourceId), cancellationToken);
            if (unusable is not null)
            {
                await ai.DeleteIndexedDocumentAsync(unusable.SourceId, cancellationToken);
                db.AIIndexedRecords.Remove(unusable);
                Audit("AI index entry removed", unusable, "No longer eligible.");
                await db.SaveChangesAsync(cancellationToken);
                return ProcessingOutcome.Processed;
            }

            var redactor = await redaction.GetRedactorAsync(cancellationToken);
            var version = AiRecordRules.ContentVersion(redactor);
            // A failed record keeps the version it failed with, so new redaction rules give it another chance.
            var current = db.AIIndexedRecords.Where(record => record.ContentVersion == version &&
                (record.EmbeddingModel != null || record.FailedAttempts >= MaxFailedAttempts));

            var incident = await incidents.AsNoTracking()
                .Where(item => !current.Any(record => record.SourceId == item.Id && record.SourceUpdatedAtUtc == item.UpdatedAtUtc))
                .OrderBy(item => item.UpdatedAtUtc).FirstOrDefaultAsync(cancellationToken);
            if (incident is not null)
            {
                var text = AiRecordRules.TextOf(incident, redactor);
                return await IndexAsync(incident.Id, AiSourceType.Incident, incident.UpdatedAtUtc, version, text,
                    new(text.Title, null, incident.CategoryId, incident.Category, null, null, nameof(KnowledgeApprovalStatus.Approved),
                        nameof(KnowledgeAccessLevel.StaffOnly), "incident", incident.TeamId, incident.AssignedToUserId), cancellationToken);
            }

            var problem = await problems.AsNoTracking()
                .Where(item => !current.Any(record => record.SourceId == item.Id && record.SourceUpdatedAtUtc == item.UpdatedAtUtc))
                .OrderBy(item => item.UpdatedAtUtc).FirstOrDefaultAsync(cancellationToken);
            if (problem is null) return ProcessingOutcome.NothingQueued;
            var problemText = AiRecordRules.TextOf(problem, redactor);
            return await IndexAsync(problem.Id, AiSourceType.Problem, problem.UpdatedAtUtc, version, problemText,
                new(problemText.Title, null, null, null, null, null, nameof(KnowledgeApprovalStatus.Approved),
                    AiRecordRules.LevelOf(problem.Sharing), "problem"), cancellationToken);
        }
        catch (AiServiceException error)
        {
            logger.LogWarning("Ticket indexing will be retried: {Failure}", error.Failure);
            return ProcessingOutcome.RetryLater;
        }
    }

    private async Task<ProcessingOutcome> IndexAsync(Guid id, AiSourceType type, DateTime updatedAtUtc, string version, AiRecordText text,
        IndexMetadata metadata, CancellationToken cancellationToken)
    {
        var record = await db.AIIndexedRecords.FindAsync([id], cancellationToken);
        if (record is null) db.AIIndexedRecords.Add(record = new AiIndexedRecord { SourceId = id, SourceType = type });
        if (record.SourceUpdatedAtUtc != updatedAtUtc || record.ContentVersion != version) record.FailedAttempts = 0;
        record.SourceUpdatedAtUtc = updatedAtUtc;
        record.ContentVersion = version;
        record.Redaction = text.Redaction;
        record.EmbeddingModel = null;
        var outcome = ProcessingOutcome.Processed;
        try
        {
            var chunks = AiRecordRules.Split(text.Text).Select((part, index) => new IndexChunk(Guid.NewGuid(), index, part, null)).ToList();
            var indexed = await ai.IndexDocumentAsync(id, new IndexDocumentRequest(metadata, chunks), cancellationToken);
            record.EmbeddingModel = indexed.EmbeddingModel;
            record.VectorCount = indexed.Vectors.Count;
            record.IndexedAtUtc = DateTime.UtcNow;
            record.FailedAttempts = 0;
            record.LastError = null;
            Audit("AI index entry written", record, $"Redaction: {text.Redaction}");
        }
        catch (AiServiceException error) when (error.Failure is AiServiceFailure.DocumentRejected or AiServiceFailure.TimedOut or AiServiceFailure.InvalidResponse)
        {
            // Outages are not caught here, so they never use up the attempts.
            record.FailedAttempts = error.Failure == AiServiceFailure.DocumentRejected ? MaxFailedAttempts : record.FailedAttempts + 1;
            record.LastError = error.Failure.ToString();
            logger.LogWarning("{SourceType} {SourceId} was not indexed: {Failure}", type, id, error.Failure);
            if (record.FailedAttempts < MaxFailedAttempts) outcome = ProcessingOutcome.RetryLater;
            else Audit("AI indexing failed", record, $"Reason: {error.Failure}");
        }
        await db.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    private void Audit(string action, AiIndexedRecord record, string details) => audit.Record(null, action,
        record.SourceType == AiSourceType.Incident ? "Incident" : "ProblemRecord", record.SourceId.ToString(), details, DateTime.UtcNow);
}
