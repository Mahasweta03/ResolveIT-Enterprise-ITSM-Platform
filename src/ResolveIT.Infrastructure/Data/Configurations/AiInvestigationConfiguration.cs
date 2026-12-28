using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class AiInvestigationConfiguration : IEntityTypeConfiguration<AiInvestigation>,
    IEntityTypeConfiguration<AiInvestigationSource>
{
    public void Configure(EntityTypeBuilder<AiInvestigation> builder)
    {
        builder.ToTable("AIInvestigations");
        builder.HasIndex(item => new { item.IncidentId, item.CreatedAtUtc });
        builder.Property(item => item.Model).HasMaxLength(100).IsRequired();
        builder.Property(item => item.EvidenceStrength).HasMaxLength(20).IsRequired();
        builder.Property(item => item.Confidence).HasMaxLength(20).IsRequired();
        builder.HasOne(item => item.Incident).WithMany().HasForeignKey(item => item.IncidentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(item => item.RequestedBy).WithMany().HasForeignKey(item => item.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(item => item.Sources).WithOne().HasForeignKey(item => item.InvestigationId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<AiInvestigationSource> builder)
    {
        builder.ToTable("AIInvestigationSources");
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Title).HasMaxLength(500).IsRequired();
    }
}
