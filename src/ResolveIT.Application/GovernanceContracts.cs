using System.ComponentModel.DataAnnotations;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Application;

public sealed record AiFeedbackItem(AiFeedbackType FeedbackType, string? Comments);
public sealed record AiFeedbackRequest([param: Required, EnumDataType(typeof(AiFeedbackType))] AiFeedbackType? FeedbackType,
    [param: StringLength(2000)] string? Comments = null);

/// <summary>Usage, speed, failures and feedback of the AI features from FromUtc until now. It holds no questions and no user names.</summary>
public sealed record AiMonitoringResponse(DateTime FromUtc, int Days, AiUsageTotals Totals, IReadOnlyList<AiLatency> Latencies,
    IReadOnlyList<AiDailyUsage> Daily, IReadOnlyList<AiFailureCount> Failures, AiIndexingHealth Indexing, AiFeedbackReport Feedback, int DeniedRequests);
/// <summary>Calls are all requests to the AI service, also those made in the background.</summary>
public sealed record AiUsageTotals(int Questions, int Investigations, int Summaries, int Searches, int Calls, int FailedCalls,
    long EmbeddingTokens, long InputTokens, long OutputTokens);
/// <summary>Successful calls only. 95% of them were at least as fast as P95Ms.</summary>
public sealed record AiLatency(string Name, int Count, int MedianMs, int P95Ms, int MaxMs);
public sealed record AiDailyUsage(DateTime DateUtc, int Questions, int FailedCalls);
public sealed record AiFailureCount(string Operation, string Failure, int Count);
/// <summary>FailedDocuments and FailedRecords are the present state. FailedCalls counts the chosen period.</summary>
public sealed record AiIndexingHealth(int FailedDocuments, int WaitingDocuments, int FailedRecords, int FailedCalls);
public sealed record AiFeedbackReport(IReadOnlyList<AiFeedbackCount> Types, IReadOnlyList<AiFeedbackWeek> Weeks, IReadOnlyList<AiFeedbackComment> Comments);
public sealed record AiFeedbackCount(AiFeedbackType Type, int Count);
public sealed record AiFeedbackWeek(DateTime FromUtc, int Helpful, int Problems);
/// <summary>The user is not named. Administrators cannot open the conversation.</summary>
public sealed record AiFeedbackComment(DateTime CreatedAtUtc, string ResponseType, AiFeedbackType Type, string Comments);
