using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class UserMfaConfiguration : DbEntityConfig<UserMfa>
{
    public override void Configure(EntityTypeBuilder<UserMfa> builder)
    {
        builder.ToTable("user_mfa", "auth");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.UserId).IsUnique();
        builder.HasIndex(x => x.ChallengeHash).IsUnique();
        builder.Property(x => x.ChallengeHash).HasMaxLength(64);
        builder.Property(x => x.PendingSessionId).HasMaxLength(64);
        builder.Property(x => x.ProtectedSecret).HasMaxLength(2048);
        builder.Property(x => x.PendingProtectedSecret).HasMaxLength(2048);
        builder.Property(x => x.RecoveryCodeHashes).HasColumnType("jsonb");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
