using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ResolveIT.Domain.Entities;

namespace ResolveIT.Infrastructure.Data.Configurations;

public sealed class TeamMemberConfiguration : IEntityTypeConfiguration<TeamMember>
{
    public void Configure(EntityTypeBuilder<TeamMember> builder)
    {
        builder.Property(member => member.Id).HasColumnName("TeamMemberId");
        builder.HasIndex(member => new { member.TeamId, member.UserId }).IsUnique();
        builder.HasOne(member => member.Team).WithMany(team => team.TeamMembers)
            .HasForeignKey(member => member.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(member => member.User).WithMany()
            .HasForeignKey(member => member.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
