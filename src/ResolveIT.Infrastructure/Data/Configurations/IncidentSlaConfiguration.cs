using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class IncidentSlaConfiguration : IEntityTypeConfiguration<IncidentSla>
{
    public void Configure(EntityTypeBuilder<IncidentSla> builder)
    {
        builder.HasIndex(sla => sla.IncidentId).IsUnique();
        builder.HasIndex(sla => sla.ResponseDeadlineUtc);
        builder.HasIndex(sla => sla.ResolutionDeadlineUtc);
        builder.HasOne(sla => sla.SlaPolicy).WithMany(policy => policy.IncidentSlas)
            .HasForeignKey(sla => sla.SlaPolicyId).OnDelete(DeleteBehavior.Restrict);
    }
}
