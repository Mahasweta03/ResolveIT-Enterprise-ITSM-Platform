using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class SlaPolicyConfiguration : IEntityTypeConfiguration<SlaPolicy>
{
    public void Configure(EntityTypeBuilder<SlaPolicy> builder)
    {
        builder.Property(policy => policy.Name).HasMaxLength(100).IsRequired();
        builder.ToTable("SlaPolicies", table =>
        {
            table.HasCheckConstraint("CK_SlaPolicies_ResponseMinutes", "[ResponseMinutes] > 0");
            table.HasCheckConstraint("CK_SlaPolicies_ResolutionMinutes", "[ResolutionMinutes] > 0");
        });
    }
}
