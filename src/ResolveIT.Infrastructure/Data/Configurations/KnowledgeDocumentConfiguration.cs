using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class KnowledgeDocumentConfiguration : IEntityTypeConfiguration<KnowledgeDocument>
{
    public void Configure(EntityTypeBuilder<KnowledgeDocument> builder)
    {
        builder.ToTable("KnowledgeDocuments");
        builder.Property(document => document.Title).HasMaxLength(200).IsRequired();
        builder.Property(document => document.FileName).HasMaxLength(260).IsRequired();
        builder.Property(document => document.StorageKey).HasMaxLength(100).IsRequired();
        builder.Property(document => document.ReviewComment).HasMaxLength(1000);
        builder.Property(document => document.ProcessingError).HasMaxLength(1000);
        builder.Property(document => document.IndexingError).HasMaxLength(1000);
        builder.Property(document => document.EmbeddingModel).HasMaxLength(100);
        builder.HasIndex(document => document.StorageKey).IsUnique();
        builder.HasIndex(document => new { document.ApprovalStatus, document.AccessLevel });
        builder.HasIndex(document => document.CreatedAtUtc);
        builder.HasOne(document => document.Category).WithMany()
            .HasForeignKey(document => document.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(document => document.Department).WithMany()
            .HasForeignKey(document => document.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(document => document.UploadedBy).WithMany()
            .HasForeignKey(document => document.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(document => document.ReviewedBy).WithMany()
            .HasForeignKey(document => document.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("DocumentChunks");
        builder.Property(chunk => chunk.ChunkText).IsRequired();
        builder.Property(chunk => chunk.VectorId).HasMaxLength(100);
        builder.HasIndex(chunk => chunk.VectorId).IsUnique().HasFilter("[VectorId] IS NOT NULL");
        builder.HasIndex(chunk => new { chunk.DocumentId, chunk.ChunkIndex }).IsUnique();
        builder.HasOne(chunk => chunk.Document).WithMany(document => document.Chunks)
            .HasForeignKey(chunk => chunk.DocumentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AiIndexingJobConfiguration : IEntityTypeConfiguration<AiIndexingJob>
{
    public void Configure(EntityTypeBuilder<AiIndexingJob> builder)
    {
        builder.ToTable("AIIndexingJobs");
        builder.Property(job => job.ErrorMessage).HasMaxLength(1000);
        builder.HasIndex(job => new { job.JobStatus, job.CreatedAtUtc });
        // At most one queued (0) or running (1) job per document.
        builder.HasIndex(job => job.DocumentId, "IX_AIIndexingJobs_DocumentId_Active")
            .IsUnique().HasFilter("[JobStatus] IN (0, 1)");
        builder.HasOne(job => job.Document).WithMany(document => document.Jobs)
            .HasForeignKey(job => job.DocumentId).OnDelete(DeleteBehavior.Cascade);
    }
}
