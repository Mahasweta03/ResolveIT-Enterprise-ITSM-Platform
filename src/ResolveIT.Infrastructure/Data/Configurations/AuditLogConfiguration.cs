using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.Property(log => log.Action).HasMaxLength(100).IsRequired();
        builder.Property(log => log.EntityType).HasMaxLength(50).IsRequired();
        builder.Property(log => log.EntityId).HasMaxLength(450).IsRequired();
        builder.Property(log => log.Details).HasMaxLength(2000);
        builder.Property(log => log.Outcome).HasMaxLength(20);
        builder.Property(log => log.CorrelationId).HasMaxLength(64);
        builder.HasIndex(log => log.CorrelationId);
        builder.HasIndex(log => new { log.CreatedAtUtc, log.Id });
        builder.HasIndex(log => new { log.ActorUserId, log.CreatedAtUtc });
        builder.HasIndex(log => new { log.EntityType, log.EntityId, log.CreatedAtUtc });
        builder.HasOne(log => log.Actor).WithMany()
            .HasForeignKey(log => log.ActorUserId).OnDelete(DeleteBehavior.SetNull);
    }
}
