using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class IncidentAssignmentConfiguration : IEntityTypeConfiguration<IncidentAssignment>
{
    public void Configure(EntityTypeBuilder<IncidentAssignment> builder)
    {
        builder.ToTable("IncidentAssignments");
        builder.HasKey(assignment => assignment.AssignmentId);
        builder.HasIndex(assignment => assignment.AssignedToUserId);
        builder.HasIndex(assignment => assignment.TeamId);
        builder.HasIndex(assignment => assignment.IncidentId).IsUnique().HasFilter("[IsCurrent] = 1");
        builder.Property(assignment => assignment.AssignmentInstructions).HasMaxLength(2000);
        builder.HasOne(assignment => assignment.Incident).WithMany()
            .HasForeignKey(assignment => assignment.IncidentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(assignment => assignment.AssignedTo).WithMany()
            .HasForeignKey(assignment => assignment.AssignedToUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(assignment => assignment.AssignedBy).WithMany()
            .HasForeignKey(assignment => assignment.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(assignment => assignment.Team).WithMany()
            .HasForeignKey(assignment => assignment.TeamId).OnDelete(DeleteBehavior.Restrict);
    }
}
