using System.Security.Claims;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Services;

/// <summary>The one place that decides who can read a knowledge document. Every read must go through it.</summary>
public sealed class KnowledgeAccessService(ResolveItDbContext db)
{
    public IQueryable<KnowledgeDocument> ApplyReadScope(ClaimsPrincipal user, IQueryable<KnowledgeDocument> query)
    {
        if (IncidentAccessService.IsAdministrator(user)) return query;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return query.Where(_ => false);
        var isStaff = IsStaff(user);
        // DepartmentId is set by admins. Users can edit their own Department text, so it must not be used here.
        return query.Where(document => document.ApprovalStatus == KnowledgeApprovalStatus.Approved &&
            (document.AccessLevel == KnowledgeAccessLevel.AllEmployees ||
             (document.AccessLevel == KnowledgeAccessLevel.StaffOnly && isStaff) ||
             (document.AccessLevel == KnowledgeAccessLevel.DepartmentOnly && document.DepartmentId != null &&
              db.Users.Any(item => item.Id == userId && item.DepartmentId == document.DepartmentId))));
    }

    private static bool IsStaff(ClaimsPrincipal user) =>
        user.IsInRole(ApplicationRoles.IncidentManager) || user.IsInRole(ApplicationRoles.SupportEngineer);
}
