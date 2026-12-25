using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasIndex(notification => new { notification.UserId, notification.IsRead, notification.CreatedAtUtc });
        builder.Property(notification => notification.DeduplicationKey).HasMaxLength(200);
        builder.HasIndex(notification => new { notification.UserId, notification.DeduplicationKey })
            .IsUnique()
            .HasFilter("[DeduplicationKey] IS NOT NULL");
        builder.HasOne(notification => notification.User).WithMany()
            .HasForeignKey(notification => notification.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
