namespace Common.Contracts.Shared;

/// <summary>Error body of the account, room, order and payment endpoints.</summary>
public class ErrorModel
{
    public string? Title { get; set; }
    public int StatusCode { get; set; }
    public string? ErrorMessage { get; set; }
}
