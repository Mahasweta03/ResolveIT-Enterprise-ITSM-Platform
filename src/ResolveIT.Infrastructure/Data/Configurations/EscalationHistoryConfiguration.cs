using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class EscalationHistoryConfiguration : IEntityTypeConfiguration<EscalationHistory>
{
    public void Configure(EntityTypeBuilder<EscalationHistory> builder)
    {
        builder.Property(history => history.EventKey).HasMaxLength(200).IsRequired();
        builder.Property(history => history.SlaStage).HasMaxLength(20).IsRequired();
        builder.Property(history => history.EventType).HasMaxLength(20).IsRequired();
        builder.HasIndex(history => history.EventKey).IsUnique();
        builder.HasIndex(history => new { history.IncidentId, history.CreatedAtUtc });
        builder.HasOne(history => history.Incident).WithMany()
            .HasForeignKey(history => history.IncidentId).OnDelete(DeleteBehavior.Cascade);
    }
}
