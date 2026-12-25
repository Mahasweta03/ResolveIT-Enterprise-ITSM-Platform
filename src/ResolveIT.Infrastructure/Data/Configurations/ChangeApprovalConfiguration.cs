using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class ChangeApprovalConfiguration : IEntityTypeConfiguration<ChangeApproval>
{
    public void Configure(EntityTypeBuilder<ChangeApproval> builder)
    {
        builder.HasIndex(approval => new { approval.ChangeRequestId, approval.CreatedAtUtc });
        builder.HasOne(approval => approval.ChangeRequest).WithMany(change => change.Approvals)
            .HasForeignKey(approval => approval.ChangeRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(approval => approval.Approver).WithMany()
            .HasForeignKey(approval => approval.ApproverUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
