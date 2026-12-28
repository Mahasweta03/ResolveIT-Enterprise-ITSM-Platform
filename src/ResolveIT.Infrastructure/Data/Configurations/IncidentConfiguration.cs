using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.Property(incident => incident.Category).HasMaxLength(100);
        builder.Property(incident => incident.ResolutionSummary).HasColumnType("nvarchar(max)");
        builder.Property(incident => incident.Application).HasMaxLength(120);
        builder.Property(incident => incident.ErrorMessage).HasMaxLength(4000);
        builder.Property(incident => incident.RootCause).HasMaxLength(4000);
        builder.HasIndex(incident => incident.TicketNumber).IsUnique();
        builder.HasIndex(incident => incident.Status);
        builder.HasIndex(incident => incident.Priority);
        builder.HasIndex(incident => incident.CreatedAtUtc);
        builder.HasIndex(incident => incident.CreatedByUserId);
        builder.HasIndex(incident => incident.AssignedToUserId);
        builder.HasIndex(incident => incident.TeamId);
        builder.HasIndex(incident => incident.CategoryId);
        builder.HasOne(incident => incident.CategoryRecord).WithMany(category => category.Incidents)
            .HasForeignKey(incident => incident.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(incident => incident.CreatedBy).WithMany()
            .HasForeignKey(incident => incident.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(incident => incident.AssignedTo).WithMany()
            .HasForeignKey(incident => incident.AssignedToUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(incident => incident.Team).WithMany()
            .HasForeignKey(incident => incident.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(incident => incident.Sla).WithOne(sla => sla.Incident)
            .HasForeignKey<IncidentSla>(sla => sla.IncidentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(incident => incident.Comments).WithOne(comment => comment.Incident)
            .HasForeignKey(comment => comment.IncidentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(incident => incident.History).WithOne(history => history.Incident)
            .HasForeignKey<IncidentHistory>(history => history.IncidentId).OnDelete(DeleteBehavior.Restrict);
    }
}
