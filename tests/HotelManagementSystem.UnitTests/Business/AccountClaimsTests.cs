using System.Security.Claims;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class AccountClaimsTests
{
    [Theory]
    [InlineData(new string[0], "User")]
    [InlineData(new[] { "offline_access", "admin" }, "User")]
    [InlineData(new[] { "Admin", "Developer" }, "Admin,Developer")]
    public void Without_mappings_only_the_application_role_names_count(string[] values, string expected) =>
        Assert.Equal(expected, Roles(new() { RoleClaim = "roles" }, values));

    [Theory]
    [InlineData(new[] { "staff" }, "Admin")]
    [InlineData(new[] { "Admin" }, "User")]
    [InlineData(new[] { "odd" }, "User")]
    public void Configured_mappings_replace_the_identity_mapping(string[] values, string expected) =>
        Assert.Equal(expected, Roles(new()
        {
            RoleClaim = "roles",
            RoleMappings = new() { ["staff"] = "Admin", ["odd"] = "Root" },
        }, values));

    private static string Roles(AccountProviderOptions provider, string[] values) => string.Join(',',
        RoleMapping.Map(TestSignIn.Token("s", null, false, null, values), provider).Order());

    [Fact]
    public void A_token_cannot_grant_itself_an_account_or_a_role()
    {
        var token = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "s1"), new Claim(AccountClaims.UserId, "victim"),
            new Claim(AccountClaims.Role, AppRoles.Admin), new Claim("HMS:UID", "victim"),
            new Claim(ClaimTypes.Role, AppRoles.Admin),
        ], "Test", "sub", ClaimTypes.Role));

        var principal = AccountClaims.Apply(token,
            new AccountResolution("keycloak", LinkStatus.EmailUnverified, null, "Ann", "ann@example.test"));

        Assert.False(principal.IsInRole(AppRoles.Admin));
        Assert.Null(principal.FindFirst(AccountClaims.UserId));
        var refused = Assert.Throws<AppException>(() => AccountClaims.RequireActor(principal));
        Assert.Equal(ErrorCodes.AccountNotLinked, refused.Code);
    }

    [Fact]
    public void A_linked_account_is_read_back_as_it_was_applied()
    {
        var account = new AccountResolution("keycloak", LinkStatus.Ok,
            new Actor("u1", "Ann", new HashSet<string> { AppRoles.Admin }), "Ann", null);

        var read = AccountClaims.Read(AccountClaims.Apply(TestSignIn.Token("s1", null, false), account));

        Assert.Equal(("keycloak", LinkStatus.Ok, "Ann"), (read.ProviderKey, read.LinkStatus, read.Name));
        Assert.Equal("u1", read.Actor!.UserId);
        Assert.Equal([AppRoles.Admin], read.Actor.Roles);
    }
}
