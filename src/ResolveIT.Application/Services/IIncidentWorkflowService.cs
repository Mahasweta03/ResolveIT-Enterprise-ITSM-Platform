using ResolveIT.Domain.Entities;

namespace ResolveIT.Application.Services;

/// <summary>Application workflows for atomic incident persistence operations.</summary>
public interface IIncidentWorkflowService
{
    Task<Incident> CreateAsync(CreateIncidentRequest request, string actorUserId, CancellationToken cancellationToken = default);
}
