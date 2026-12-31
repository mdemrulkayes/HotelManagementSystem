using System.Security.Claims;
using Business.Accounts;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class AccountServiceTests : IAsyncLifetime
{
    private SqlDatabase? _database;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SqlDatabase Database => _database!;

    public async ValueTask InitializeAsync() => _database = await SqlDatabase.CreateAsync();

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
            await _database.DisposeAsync();
    }

    private AccountService Service(params IInterceptor[] interceptors) => new(
        Database.Factory(interceptors),
        Options.Create(new AccountOptions
        {
            Providers = new()
            {
                ["keycloak"] = new() { DisplayName = "Keycloak", RoleClaim = "roles" },
                ["other"] = new() { DisplayName = "Other", RoleClaim = "roles" },
            },
        }),
        NullLogger<AccountService>.Instance);

    private Task<AccountResolution> SignInAsync(string subject, string? email, bool verified, string provider = "keycloak",
        string? name = "Ann") =>
        Service().ResolveAsync(provider, TestSignIn.Token(subject, email, verified, name), Token);

    private async Task<string> AddAccountAsync(string email, bool confirmed = false, bool deleted = false)
    {
        var user = new ApplicationUser
        {
            UserName = $"{Guid.NewGuid():N}",
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = confirmed,
            IsDeleted = deleted,
            Name = "Old name",
            PhoneNumber = "12345",
        };
        await using var db = Database.Context();
        db.Users.Add(user);
        await db.SaveChangesAsync(Token);
        return user.Id;
    }

    private async Task<(int Users, int Logins)> CountAsync()
    {
        await using var db = Database.Context();
        return (await db.Users.CountAsync(Token), await db.UserLogins.CountAsync(Token));
    }

    private async Task<ApplicationUser> UserAsync(string id)
    {
        await using var db = Database.Context();
        return await db.Users.SingleAsync(u => u.Id == id, Token);
    }

    [Fact]
    public async Task A_first_sign_in_creates_one_account_and_the_next_finds_it()
    {
        var first = await SignInAsync("s1", "ann@example.test", true);
        var second = await SignInAsync("s1", "ann@example.test", true);

        Assert.Equal(LinkStatus.Ok, first.LinkStatus);
        Assert.Equal(first.Actor!.UserId, second.Actor!.UserId);
        Assert.Equal([AppRoles.User], first.Actor.Roles);
        Assert.Equal((1, 1), await CountAsync());
        var user = await UserAsync(first.Actor.UserId);
        Assert.Equal(("keycloak|s1", "ANN@EXAMPLE.TEST", true), (user.UserName, user.NormalizedEmail, user.EmailConfirmed));
    }

    [Fact]
    public async Task An_old_account_is_linked_by_a_verified_email_whatever_its_case()
    {
        var id = await AddAccountAsync("Ann@Example.test");

        var account = await SignInAsync("s1", "ann@example.TEST", true);

        Assert.Equal(id, account.Actor!.UserId);
        Assert.Equal((1, 1), await CountAsync());
        var user = await UserAsync(id);
        Assert.Equal(("Ann", "12345", true), (user.Name, user.PhoneNumber, user.EmailConfirmed));
    }

    [Fact]
    public async Task An_unverified_email_links_and_creates_nothing_until_it_is_verified()
    {
        var id = await AddAccountAsync("ann@example.test");

        var unverified = await SignInAsync("s1", "ann@example.test", false);

        Assert.Equal(LinkStatus.EmailUnverified, unverified.LinkStatus);
        Assert.Null(unverified.Actor);
        Assert.Equal((1, 0), await CountAsync());
        Assert.Equal("Old name", (await UserAsync(id)).Name);

        Assert.Equal(id, (await SignInAsync("s1", "ann@example.test", true)).Actor!.UserId);
    }

    [Fact]
    public async Task An_account_made_by_an_unverified_sign_in_cannot_capture_the_owner()
    {
        var attacker = await SignInAsync("attacker", "ann@example.test", false);

        var owner = await SignInAsync("owner", "ann@example.test", true);

        Assert.Equal(LinkStatus.Ok, owner.LinkStatus);
        Assert.NotEqual(attacker.Actor!.UserId, owner.Actor!.UserId);
    }

    [Fact]
    public async Task A_second_identity_of_the_same_provider_is_refused()
    {
        await SignInAsync("s1", "ann@example.test", true);

        var other = await SignInAsync("s2", "ann@example.test", true);

        Assert.Equal(LinkStatus.LinkedElsewhere, other.LinkStatus);
        Assert.Null(other.Actor);
        Assert.Equal((1, 1), await CountAsync());
    }

    [Fact]
    public async Task An_address_that_only_the_database_calls_equal_is_another_person()
    {
        var id = await AddAccountAsync("ann@strasse.test");

        var account = await SignInAsync("s1", "ann@straße.test", true);

        Assert.NotEqual(id, account.Actor!.UserId);
        Assert.Equal((2, 1), await CountAsync());
    }

    [Fact]
    public async Task Another_provider_links_to_the_same_verified_account()
    {
        var first = await SignInAsync("s1", "ann@example.test", true);

        var second = await SignInAsync("s1", "ann@example.test", true, "other");

        Assert.Equal(first.Actor!.UserId, second.Actor!.UserId);
        Assert.Equal((1, 2), await CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Several_or_deleted_candidates_are_refused(bool deleted)
    {
        await AddAccountAsync("ann@example.test", deleted: deleted);
        if (!deleted)
            await AddAccountAsync("ann@example.test");

        var account = await SignInAsync("s1", "ann@example.test", true);

        Assert.Equal(LinkStatus.LinkedElsewhere, account.LinkStatus);
        Assert.Equal(0, (await CountAsync()).Logins);
    }

    [Fact]
    public async Task A_linked_account_that_was_deleted_is_refused()
    {
        var account = await SignInAsync("s1", "ann@example.test", true);
        await using (var db = Database.Context())
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.IsDeleted, true), Token);

        var again = await SignInAsync("s1", "ann@example.test", true);

        Assert.NotNull(account.Actor);
        Assert.Null(again.Actor);
    }

    [Fact]
    public async Task A_subject_that_differs_by_case_does_not_reach_the_account()
    {
        await SignInAsync("Subject", "ann@example.test", true);

        var other = await SignInAsync("subject", "eve@example.test", true);

        Assert.Equal(LinkStatus.LinkedElsewhere, other.LinkStatus);
        Assert.Null(other.Actor);
        Assert.Equal((1, 1), await CountAsync());
    }

    [Fact]
    public async Task Name_and_email_follow_the_token_and_a_new_address_is_only_as_verified_as_it_says()
    {
        var id = (await SignInAsync("s1", "ann@example.test", true)).Actor!.UserId;

        var changed = await SignInAsync("s1", "new@example.test", false, name: "Anne");

        Assert.Equal(("Anne", "new@example.test"), (changed.Name, changed.Email));
        var user = await UserAsync(id);
        Assert.Equal(("Anne", "NEW@EXAMPLE.TEST", false), (user.Name, user.NormalizedEmail, user.EmailConfirmed));
    }

    [Fact]
    public async Task A_token_without_a_subject_or_from_an_unknown_provider_is_refused()
    {
        var noSubject = new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "a@example.test")], "Test"));

        foreach (var (provider, principal) in new[]
                 {
                     ("keycloak", noSubject), ("nobody", TestSignIn.Token("s1", null, false)),
                 })
        {
            var refused = await Assert.ThrowsAsync<AppException>(
                () => Service().ResolveAsync(provider, principal, Token));
            Assert.Equal(ErrorCodes.Unauthenticated, refused.Code);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_first_requests_at_once_end_in_one_account_and_one_link(bool existing)
    {
        if (existing)
            await AddAccountAsync("ann@example.test");
        var together = new SaveTogether();
        var service = Service(together);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            service.ResolveAsync("keycloak", TestSignIn.Token("s1", "ann@example.test", true), Token), Token)));

        Assert.True(together.Met);
        Assert.All(results, r => Assert.Equal(LinkStatus.Ok, r.LinkStatus));
        Assert.Equal(results[0].Actor!.UserId, results[1].Actor!.UserId);
        Assert.Equal((1, 1), await CountAsync());
    }

    [Fact]
    public async Task Two_identities_linking_one_account_at_once_leave_one_link()
    {
        await AddAccountAsync("ann@example.test");
        var together = new SaveTogether();
        var service = Service(together);

        var results = await Task.WhenAll(new[] { "s1", "s2" }.Select(subject => Task.Run(() =>
            service.ResolveAsync("keycloak", TestSignIn.Token(subject, "ann@example.test", true), Token), Token)));

        Assert.True(together.Met);
        Assert.Equal([LinkStatus.Ok, LinkStatus.LinkedElsewhere], results.Select(r => r.LinkStatus).Order());
        Assert.Equal((1, 1), await CountAsync());
    }

    [Fact]
    public async Task The_profile_shows_the_stored_phone_and_saves_a_new_one()
    {
        var id = await AddAccountAsync("ann@example.test");
        var account = await SignInAsync("s1", "ann@example.test", true);

        var me = await Service().GetAsync(account, Token);
        Assert.Equal(("12345", "Keycloak", "keycloak"), (me.Phone, me.ProviderName, me.ProviderKey));

        Assert.Equal("+49 (30) 12-3.4",
            (await Service().UpdatePhoneAsync(account, " +49 (30) 12-3.4 ", Token)).Phone);
        Assert.Equal("+49 (30) 12-3.4", (await UserAsync(id)).PhoneNumber);
        Assert.Null((await Service().UpdatePhoneAsync(account, "  ", Token)).Phone);
    }

    [Theory]
    [InlineData("1234")]
    [InlineData("12345a")]
    [InlineData("123456789012345678901234567890123")]
    [InlineData("12345\n6")]
    public async Task A_bad_phone_number_is_a_field_error_and_changes_nothing(string phone)
    {
        var id = await AddAccountAsync("ann@example.test");
        var account = await SignInAsync("s1", "ann@example.test", true);

        var refused = await Assert.ThrowsAsync<AppException>(
            () => Service().UpdatePhoneAsync(account, phone, Token));

        Assert.Equal(ErrorCodes.ValidationFailed, refused.Code);
        Assert.Equal("phone", Assert.Single(refused.Errors!).Key);
        Assert.Equal("12345", (await UserAsync(id)).PhoneNumber);
    }

    /// <summary>Holds the first two saves until both have arrived, so both have read before either writes.</summary>
    private sealed class SaveTogether : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public bool Met => _both.Task.IsCompletedSuccessfully;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrived) == 2)
                _both.SetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            return result;
        }
    }
}
