namespace HotelManagementSystem.EndToEndTests.Infrastructure;

/// <summary>
/// Where the running stack is. <c>HMS_E2E=true</c> means the compose stack at its usual addresses;
/// <c>HMS_E2E_GUEST_URL</c> and <c>HMS_E2E_ADMIN_URL</c> name other addresses. With neither, tests skip.
/// </summary>
internal static class E2ESettings
{
    public static string? GuestUrl => Address("HMS_E2E_GUEST_URL", "http://localhost:5103");

    public static string? AdminUrl => Address("HMS_E2E_ADMIN_URL", "http://localhost:5102");

    /// <summary>A confirmed guest account, for the journeys that need to be signed in.</summary>
    public static (string Email, string Password)? Guest =>
        Value("HMS_E2E_USER_EMAIL") is { } email && Value("HMS_E2E_USER_PASSWORD") is { } password
            ? (email, password)
            : null;

    private static string? Address(string variable, string composeAddress) =>
        Value(variable)
        ?? (string.Equals(Value("HMS_E2E"), "true", StringComparison.OrdinalIgnoreCase) ? composeAddress : null);

    private static string? Value(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : null;
}
