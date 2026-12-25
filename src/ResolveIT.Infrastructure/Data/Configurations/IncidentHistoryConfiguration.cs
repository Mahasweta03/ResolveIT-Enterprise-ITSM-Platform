using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class IncidentHistoryConfiguration : IEntityTypeConfiguration<IncidentHistory>
{
    public void Configure(EntityTypeBuilder<IncidentHistory> builder)
    {
        builder.Property(history => history.Action).HasMaxLength(120).IsRequired();
        builder.HasIndex(history => new { history.IncidentId, history.CreatedAtUtc });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(history => history.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
