using ResolveIT.Application;
using System.Security.Claims;

namespace ResolveIT.Api.Services;

public interface IReportsService
{
    Task<ReportsSummaryResponse> GetSummaryAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        ClaimsPrincipal user,
        CancellationToken cancellationToken);
}
