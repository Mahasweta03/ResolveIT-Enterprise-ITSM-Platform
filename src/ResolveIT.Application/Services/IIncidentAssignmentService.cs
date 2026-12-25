using ResolveIT.Application;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Application.Services;

public interface IIncidentAssignmentService
{
    Task<IncidentAssignment> AssignAsync(Guid incidentId, IncidentAssignmentRequest request, string assignedByUserId, CancellationToken cancellationToken = default);
}
