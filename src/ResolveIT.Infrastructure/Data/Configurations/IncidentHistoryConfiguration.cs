using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class IncidentHistoryConfiguration : IEntityTypeConfiguration<IncidentHistory>
{
    public void Configure(EntityTypeBuilder<IncidentHistory> builder)
    {
        builder.Property(history => history.Action).HasMaxLength(120).IsRequired();
        builder.Property(history => history.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        // Everyone writes to the same row, so a change made at the same time must not be overwritten.
        builder.Property(history => history.UpdatedAtUtc).IsConcurrencyToken();
        builder.HasIndex(history => history.IncidentId).IsUnique();
        builder.OwnsMany(history => history.Steps, steps => steps.ToJson());
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(history => history.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
