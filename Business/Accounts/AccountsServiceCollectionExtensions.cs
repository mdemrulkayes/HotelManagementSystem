using Microsoft.Extensions.DependencyInjection;

namespace Business.Accounts;

public static class AccountsServiceCollectionExtensions
{
    /// <summary>The host also binds <see cref="AccountOptions"/> and registers the context factory.</summary>
    public static IServiceCollection AddAccounts(this IServiceCollection services) =>
        services.AddScoped<IAccountService, AccountService>();
}
