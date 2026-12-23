using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccess.Configurations;

/// <summary>
/// Accounts hold no password and no refresh token (AC-ID-07): signing in is the identity provider's work. The link
/// to a provider is a row in <c>AspNetUserLogins</c>, with the provider key as <c>LoginProvider</c> and the token's
/// subject as <c>ProviderKey</c>; both form the primary key, as Identity maps it.
/// </summary>
internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.ToTable("Users");
        builder.Ignore(x => x.PasswordHash);
        builder.Ignore(x => x.RefreshToken);
    }
}
