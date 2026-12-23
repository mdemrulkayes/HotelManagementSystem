namespace Common.Contracts.Accounts;

/// <summary>Empty clears the number; otherwise 5 to 32 digits, spaces or <c>+ - ( ) .</c></summary>
public sealed record UpdatePhoneRequest(string? Phone);
