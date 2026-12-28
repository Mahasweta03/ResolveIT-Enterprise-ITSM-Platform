using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

public static class KnowledgeRegistration
{
    public static IServiceCollection AddKnowledgeBase(this IServiceCollection services)
    {
        services.AddSingleton<IDocumentStorage>(provider =>
            new LocalDocumentStorage(provider.GetRequiredService<IConfiguration>()["KnowledgeBase:StoragePath"]));
        services.AddScoped<KnowledgeAccessService>();
        services.AddScoped<KnowledgeDocumentProcessor>();
        services.AddScoped<KnowledgeIndexer>();
        services.AddScoped<RecordIndexer>();
        services.AddOptions<RedactionOptions>().BindConfiguration(RedactionOptions.SectionName)
            .Validate(options => options.IsValid(), "Redaction:CustomPatterns contains an invalid pattern.").ValidateOnStart();
        services.AddScoped<RedactionService>();
        services.AddScoped<AiAuthorizationService>();
        services.AddScoped<AiRetrievalService>();
        services.AddScoped<AiAuditContext>();
        services.AddScoped<AiAnswerService>();
        services.AddScoped<AiFeedbackService>();
        services.AddScoped<AiMonitoringService>();
        services.AddScoped<ConversationService>();
        services.AddScoped<SimilarIncidentService>();
        services.AddScoped<InvestigationService>();
        services.AddScoped<IntelligenceService>();
        services.AddScoped<IntelligenceSummaryService>();
        services.AddAiRateLimit();
        services.AddHostedService<KnowledgeProcessingWorker>();
        return services;
    }
}
