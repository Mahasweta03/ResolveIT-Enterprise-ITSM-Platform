using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.Property(team => team.Id).HasColumnName("TeamId");
        builder.Property(team => team.Name).HasColumnName("TeamName");
        builder.HasIndex(team => team.Name).IsUnique();
        builder.Property(team => team.Name).HasMaxLength(450).IsRequired();
        builder.HasMany(team => team.Members).WithOne(user => user.Team)
            .HasForeignKey(user => user.TeamId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(team => team.TeamLeadUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
