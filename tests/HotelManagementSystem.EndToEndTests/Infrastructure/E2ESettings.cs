namespace HotelManagementSystem.EndToEndTests.Infrastructure;

/// <summary>
/// Where the running stack is. <c>HMS_E2E=true</c> means the compose stack at its usual addresses;
/// <c>HMS_E2E_GUEST_URL</c> and <c>HMS_E2E_ADMIN_URL</c> name other addresses. With neither, tests skip.
/// </summary>
internal static class E2ESettings
{
    public static string? GuestUrl => Address("HMS_E2E_GUEST_URL", "http://localhost:5103");

    public static string? AdminUrl => Address("HMS_E2E_ADMIN_URL", "http://localhost:5102");

    /// <summary>A person with only the User role at the provider (<c>demo-user</c> in the realm of the stack).</summary>
    public static (string Email, string Password)? Guest => Account("HMS_E2E_USER_EMAIL", "HMS_E2E_USER_PASSWORD");

    /// <summary>A person with the Admin role at the provider (<c>demo-admin</c> in the realm of the stack).</summary>
    public static (string Email, string Password)? Admin =>
        Account("HMS_E2E_ADMIN_USER_EMAIL", "HMS_E2E_ADMIN_USER_PASSWORD");

    private static (string Email, string Password)? Account(string email, string password) =>
        Value(email) is { } e && Value(password) is { } p ? (e, p) : null;

    private static string? Address(string variable, string composeAddress) =>
        Value(variable)
        ?? (string.Equals(Value("HMS_E2E"), "true", StringComparison.OrdinalIgnoreCase) ? composeAddress : null);

    private static string? Value(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : null;
}
