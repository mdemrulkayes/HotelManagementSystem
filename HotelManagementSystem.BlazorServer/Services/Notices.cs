namespace HotelManagementSystem.BlazorServer.Services;

/// <summary>A success message carried to the next screen of the same circuit.</summary>
public sealed class Notices
{
    private string? _success;

    public void Success(string message) => _success = message;

    public string? Take()
    {
        var message = _success;
        _success = null;
        return message;
    }
}
