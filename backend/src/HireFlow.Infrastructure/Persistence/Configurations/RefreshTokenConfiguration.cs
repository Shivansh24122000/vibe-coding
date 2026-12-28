using HireFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HireFlow.Infrastructure.Persistence.Configurations;

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens", table =>
        {
            table.HasCheckConstraint("CK_RefreshTokens_HashLength", "DATALENGTH([TokenHash]) = 32");
            table.HasCheckConstraint("CK_RefreshTokens_CsrfHashLength", "DATALENGTH([CsrfTokenHash]) = 32");
        });

        builder.HasKey(token => token.TokenId);
        builder.Property(token => token.TokenId).ValueGeneratedNever();
        builder.Property(token => token.UserId).HasColumnType("uniqueidentifier").IsRequired();
        builder.Property(token => token.TokenHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(token => token.FamilyId).HasColumnType("uniqueidentifier").IsRequired();
        builder.Property(token => token.CsrfTokenHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(token => token.ExpiresAtUtc).IsRequired();
        builder.Property(token => token.RevokedAtUtc);
        builder.Property(token => token.ReplacedByTokenId).HasColumnType("uniqueidentifier");
        builder.Property(token => token.CreatedAtUtc).IsRequired().HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(token => token.TokenHash)
            .IsUnique()
            .HasDatabaseName("UQ_RefreshTokens_TokenHash");
        builder.HasIndex(token => new { token.UserId, token.FamilyId })
            .HasDatabaseName("IX_RefreshTokens_User_Family");
        builder.HasIndex(token => new { token.FamilyId, token.ExpiresAtUtc })
            .HasDatabaseName("IX_RefreshTokens_Family_Expires");

        builder.HasOne<HireFlowUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(token => token.ReplacedByTokenId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
