using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class ProblemIncidentLinkConfiguration : IEntityTypeConfiguration<ProblemIncidentLink>
{
    public void Configure(EntityTypeBuilder<ProblemIncidentLink> builder)
    {
        builder.HasIndex(link => new { link.ProblemRecordId, link.IncidentId }).IsUnique();
        builder.HasOne(link => link.ProblemRecord).WithMany(problem => problem.IncidentLinks)
            .HasForeignKey(link => link.ProblemRecordId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(link => link.Incident).WithMany().HasForeignKey(link => link.IncidentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
