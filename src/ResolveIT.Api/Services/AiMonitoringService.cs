using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Ai;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>Every number is a count or an aggregate of stored rows.</summary>
public sealed class AiMonitoringService(ResolveItDbContext db, RedactionService redaction)
{
    private const int MaxComments = 20;

    public async Task<AiMonitoringResponse> GetAsync(int days, CancellationToken cancellationToken)
    {
        var from = DateTime.UtcNow.Date.AddDays(1 - days);
        var metrics = db.AIRequestMetrics.AsNoTracking().Where(item => item.CreatedAtUtc >= from);
        var operations = await metrics.GroupBy(item => item.Operation).Select(group => new
        {
            Name = group.Key, Count = group.Count(), Failed = group.Sum(item => item.Failure == null ? 0 : 1),
            Embedding = group.Sum(item => (long)(item.EmbeddingTokens ?? 0)), Input = group.Sum(item => (long)(item.InputTokens ?? 0)),
            Output = group.Sum(item => (long)(item.OutputTokens ?? 0))
        }).ToListAsync(cancellationToken);
        int Count(string name) => operations.Where(item => item.Name == name).Sum(item => item.Count);
        int Failed(params string[] names) => operations.Where(item => names.Contains(item.Name)).Sum(item => item.Failed);

        var perDay = await metrics.GroupBy(item => item.CreatedAtUtc.Date).Select(group => new
        {
            Date = group.Key, Questions = group.Sum(item => item.Operation == AiOperations.Understand ? 1 : 0),
            Failed = group.Sum(item => item.Failure == null ? 0 : 1)
        }).ToDictionaryAsync(item => item.Date, cancellationToken);
        var failures = await metrics.Where(item => item.Failure != null).GroupBy(item => new { item.Operation, item.Failure })
            .Select(group => new { group.Key.Operation, group.Key.Failure, Count = group.Count() }).ToListAsync(cancellationToken);

        var latencies = new List<AiLatency?>
        {
            // Indexing also makes embeddings, but in large batches, so it would hide how long a user waits.
            await LatencyAsync("Embedding of a question", AiOperations.Search, item => item.EmbeddingMs),
            await LatencyAsync("Vector database", AiOperations.Search, item => item.VectorSearchMs),
            await LatencyAsync("Whole search", AiOperations.Search, item => item.DurationMs),
            await LatencyAsync("Language model: understand a question", AiOperations.Understand, item => item.LanguageModelMs),
            await LatencyAsync("Language model: write and check an answer", AiOperations.Answer, item => item.LanguageModelMs),
            await LatencyAsync("Language model: investigation", AiOperations.Investigate, item => item.LanguageModelMs),
            await LatencyAsync("Language model: summary", AiOperations.Summarize, item => item.LanguageModelMs)
        };

        return new(DateTime.SpecifyKind(from, DateTimeKind.Utc), days,
            new(Count(AiOperations.Understand), Count(AiOperations.Investigate), Count(AiOperations.Summarize), Count(AiOperations.Search),
                operations.Sum(item => item.Count), operations.Sum(item => item.Failed),
                operations.Sum(item => item.Embedding), operations.Sum(item => item.Input), operations.Sum(item => item.Output)),
            latencies.OfType<AiLatency>().ToList(),
            Enumerable.Range(0, days).Select(day => DateTime.SpecifyKind(from.AddDays(day), DateTimeKind.Utc)).Select(date =>
                new AiDailyUsage(date, perDay.GetValueOrDefault(date)?.Questions ?? 0, perDay.GetValueOrDefault(date)?.Failed ?? 0)).ToList(),
            failures.OrderByDescending(item => item.Count).ThenBy(item => item.Operation).Select(item => new AiFailureCount(item.Operation, item.Failure!, item.Count)).ToList(),
            new(await db.KnowledgeDocuments.CountAsync(item => item.IndexingStatus == VectorIndexingStatus.Failed, cancellationToken),
                await db.KnowledgeDocuments.CountAsync(item => item.ProcessingStatus == DocumentProcessingStatus.Completed && item.IndexingStatus == VectorIndexingStatus.Pending, cancellationToken),
                await db.AIIndexedRecords.CountAsync(item => item.EmbeddingModel == null && item.FailedAttempts >= RecordIndexer.MaxFailedAttempts, cancellationToken),
                Failed(AiOperations.Index, AiOperations.DeleteIndex)),
            await FeedbackAsync(from, days, cancellationToken),
            await db.AuditLogs.CountAsync(item => item.CreatedAtUtc >= from && item.Outcome == AiAuditMiddleware.Denied, cancellationToken));

        async Task<AiLatency?> LatencyAsync(string name, string operation, Expression<Func<AiRequestMetric, int?>> value)
        {
            var values = metrics.Where(item => item.Operation == operation && item.Failure == null).Select(value).Where(item => item != null).Select(item => item!.Value);
            var count = await values.CountAsync(cancellationToken);
            if (count == 0) return null;
            var ordered = values.OrderBy(item => item);
            Task<int> At(double share) => ordered.Skip((int)Math.Ceiling(count * share) - 1).FirstAsync(cancellationToken);
            return new(name, count, await At(0.5), await At(0.95), await values.MaxAsync(cancellationToken));
        }
    }

    private async Task<AiFeedbackReport> FeedbackAsync(DateTime from, int days, CancellationToken cancellationToken)
    {
        var feedback = db.AIFeedback.AsNoTracking().Where(item => item.CreatedAtUtc >= from);
        var rows = await feedback.GroupBy(item => new { item.CreatedAtUtc.Date, item.FeedbackType })
            .Select(group => new { group.Key.Date, group.Key.FeedbackType, Count = group.Count() }).ToListAsync(cancellationToken);
        var comments = await feedback.Where(item => item.Comments != null).OrderByDescending(item => item.CreatedAtUtc).Take(MaxComments)
            .Select(item => new { item.CreatedAtUtc, item.ResponseType, item.FeedbackType, item.Comments }).ToListAsync(cancellationToken);
        // Again when it is shown: older comments were stored before this rule, or before a new pattern.
        var redactor = await redaction.GetRedactorAsync(cancellationToken);
        return new(
            Enum.GetValues<AiFeedbackType>().Select(type => new AiFeedbackCount(type, rows.Where(row => row.FeedbackType == type).Sum(row => row.Count))).ToList(),
            Enumerable.Range(0, (days + 6) / 7).Select(week => from.AddDays(week * 7)).Select(start =>
            {
                var week = rows.Where(row => row.Date >= start && row.Date < start.AddDays(7)).ToList();
                return new AiFeedbackWeek(DateTime.SpecifyKind(start, DateTimeKind.Utc), week.Where(row => row.FeedbackType == AiFeedbackType.Helpful).Sum(row => row.Count),
                    week.Where(row => row.FeedbackType != AiFeedbackType.Helpful).Sum(row => row.Count));
            }).ToList(),
            comments.Select(item => new AiFeedbackComment(item.CreatedAtUtc, item.ResponseType.ToString(), item.FeedbackType,
                redactor.Redact(item.Comments!) is { IsTrusted: true } safe ? safe.Text : "(withheld: it may contain sensitive data)")).ToList());
    }
}
