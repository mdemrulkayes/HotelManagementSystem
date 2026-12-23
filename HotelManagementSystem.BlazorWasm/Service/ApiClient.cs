using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>Every API call goes through here, so that no failure reaches a page as raw exception text.</summary>
public sealed class ApiClient(HttpClient client)
{
    public const string UnreachableText = "We can't reach the hotel service right now. Check your connection and try again.";
    public const string ServerErrorText = "Something went wrong on our side. Try again.";
    public const string RefusedText = "The request was refused.";

    public Task<T> GetAsync<T>(string path, string? token = null) => SendAsync<T>(HttpMethod.Get, path, null, token);

    public Task<T> PostAsync<T>(string path, object body, string? token = null) =>
        SendAsync<T>(HttpMethod.Post, path, body, token);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, string? token)
    {
        if (client.BaseAddress is null)
            throw new ApiException(UnreachableText);

        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType());
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        try
        {
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                throw await FailureAsync(response);

            return await response.Content.ReadFromJsonAsync<T>() ?? throw new ApiException(ServerErrorText);
        }
        // Network failure, the 30 second timeout, or a body that is not what was promised.
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            throw new ApiException(UnreachableText, innerException: e);
        }
    }

    private static async Task<ApiException> FailureAsync(HttpResponseMessage response)
    {
        var status = response.StatusCode;
        JsonElement body = default;
        try
        {
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            // Not JSON (a proxy page, an empty 401): the status alone decides.
        }

        var referenceId = Text(body, "referenceId")
            ?? (response.Headers.TryGetValues("X-Reference-Id", out var values) ? values.FirstOrDefault() : null);

        // A 500 carries nothing for the user. 503 (payments off) does.
        if ((int)status >= 500 && status != HttpStatusCode.ServiceUnavailable)
            return new ApiException(ServerErrorText, status, referenceId);

        var message = Text(body, "detail") ?? Text(body, "errorMessage") ?? FieldErrors(body)
            ?? ((int)status >= 500 ? ServerErrorText : RefusedText);
        return new ApiException(message, status, referenceId);
    }

    private static string? Text(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static string? FieldErrors(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("errors", out var errors)
            || errors.ValueKind != JsonValueKind.Object)
            return null;

        var messages = errors.EnumerateObject()
            .Where(field => field.Value.ValueKind == JsonValueKind.Array)
            .SelectMany(field => field.Value.EnumerateArray())
            .Select(message => message.ToString())
            .ToList();
        return messages.Count > 0 ? string.Join('\n', messages) : null;
    }
}
