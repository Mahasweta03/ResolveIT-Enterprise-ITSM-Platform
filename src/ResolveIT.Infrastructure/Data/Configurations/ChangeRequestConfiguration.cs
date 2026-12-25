using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class ChangeRequestConfiguration : IEntityTypeConfiguration<ChangeRequest>
{
    public void Configure(EntityTypeBuilder<ChangeRequest> builder)
    {
        builder.HasIndex(change => new { change.Status, change.UpdatedAtUtc });
        builder.HasOne(change => change.RequestedBy).WithMany()
            .HasForeignKey(change => change.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
