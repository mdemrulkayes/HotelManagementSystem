namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>Asks a provider for its discovery document, to say "unavailable" instead of failing half way.</summary>
public class ProviderProbe(HttpClient client)
{
    public virtual async Task<bool> IsReachableAsync(string authority)
    {
        try
        {
            using var response = await client.GetAsync($"{authority.TrimEnd('/')}/.well-known/openid-configuration");
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }
}
