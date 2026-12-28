using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class AiConversationConfiguration : IEntityTypeConfiguration<AiConversation>, IEntityTypeConfiguration<AiConversationMessage>
{
    public void Configure(EntityTypeBuilder<AiConversation> builder)
    {
        builder.ToTable("AIConversations");
        builder.HasIndex(item => new { item.UserId, item.UpdatedAtUtc });
        builder.Property(item => item.Title).HasMaxLength(200).IsRequired();
        builder.HasOne(item => item.User).WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(item => item.Messages).WithOne().HasForeignKey(item => item.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<AiConversationMessage> builder)
    {
        builder.ToTable("AIConversationMessages");
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.HasIndex(item => new { item.ConversationId, item.CreatedAtUtc });
        builder.Property(item => item.Role).HasConversion<string>().HasMaxLength(20);
    }
}
