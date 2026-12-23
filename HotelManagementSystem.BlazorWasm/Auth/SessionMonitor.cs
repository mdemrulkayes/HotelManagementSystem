namespace HotelManagementSystem.BlazorWasm.Auth;

/// <summary>Says when a signed-in session could not be renewed, so that the page can show the session-ended banner.</summary>
public sealed class SessionMonitor
{
    public bool HasEnded { get; private set; }

    public event Action? Changed;

    public void MarkEnded() => Set(true);

    public void Clear() => Set(false);

    private void Set(bool ended)
    {
        if (HasEnded == ended)
            return;

        HasEnded = ended;
        Changed?.Invoke();
    }
}
