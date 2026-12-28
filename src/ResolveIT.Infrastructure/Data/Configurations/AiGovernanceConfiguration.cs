using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class AiGovernanceConfiguration : IEntityTypeConfiguration<AiFeedback>, IEntityTypeConfiguration<AiRequestMetric>
{
    public void Configure(EntityTypeBuilder<AiFeedback> builder)
    {
        builder.ToTable("AIFeedback");
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.ResponseType).HasConversion<string>().HasMaxLength(30);
        builder.Property(item => item.FeedbackType).HasConversion<string>().HasMaxLength(30);
        builder.Property(item => item.Comments).HasMaxLength(2000);
        builder.HasIndex(item => new { item.ResponseId, item.UserId }).IsUnique();
        builder.HasIndex(item => item.CreatedAtUtc);
        builder.HasOne(item => item.User).WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<AiRequestMetric> builder)
    {
        builder.ToTable("AIRequestMetrics");
        builder.Property(item => item.CorrelationId).HasMaxLength(64);
        builder.Property(item => item.Operation).HasMaxLength(30).IsRequired();
        builder.Property(item => item.Failure).HasMaxLength(30);
        builder.HasIndex(item => new { item.CreatedAtUtc, item.Operation });
    }
}
