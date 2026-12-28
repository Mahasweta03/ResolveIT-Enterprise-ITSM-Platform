using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class AiIndexedRecordConfiguration : IEntityTypeConfiguration<AiIndexedRecord>
{
    public void Configure(EntityTypeBuilder<AiIndexedRecord> builder)
    {
        builder.ToTable("AIIndexedRecords");
        builder.HasKey(record => record.SourceId);
        builder.Property(record => record.SourceId).ValueGeneratedNever();
        builder.Property(record => record.EmbeddingModel).HasMaxLength(100);
        builder.Property(record => record.ContentVersion).HasMaxLength(50).IsRequired();
        builder.Property(record => record.LastError).HasMaxLength(200);
        builder.Property(record => record.Redaction).HasMaxLength(500);
    }
}
