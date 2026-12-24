using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Common.Contracts.Bookings;

namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>Every API call goes through here, so that no failure reaches a page as raw exception text.</summary>
public sealed class ApiClient(HttpClient client)
{
    public const string UnreachableText = "We can't reach the hotel service right now. Check your connection and try again.";
    public const string ServerErrorText = "Something went wrong on our side. Try again.";
    public const string RefusedText = "The request was refused.";

    // No token here: the HttpClient adds it to calls to the API.
    public Task<T> GetAsync<T>(string path) => SendAsync<T>(HttpMethod.Get, path, null);

    public Task<T> PostAsync<T>(string path, object? body = null) => SendAsync<T>(HttpMethod.Post, path, body);

    public Task<T> PutAsync<T>(string path, object body) => SendAsync<T>(HttpMethod.Put, path, body);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body)
    {
        if (client.BaseAddress is null)
            throw new ApiException(UnreachableText);

        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType());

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
        var code = Text(body, "code");
        if ((int)status >= 500 && status != HttpStatusCode.ServiceUnavailable)
            return new ApiException(ServerErrorText, status, referenceId, code: code);

        var message = Text(body, "detail") ?? Text(body, "errorMessage") ?? FieldErrors(body)
            ?? ((int)status >= 500 ? ServerErrorText : RefusedText);
        return new ApiException(message, status, referenceId, code: code, bookingId: Number(body, "bookingId"),
            fieldErrors: FieldErrorMap(body), currentStatus: CurrentStatusOf(body));
    }

    private static string? Text(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static int? Number(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    private static BookingStatus? CurrentStatusOf(JsonElement body)
    {
        var text = Text(body, "currentStatus");
        return text is not null && Enum.GetValues<BookingStatus>().Select(s => (BookingStatus?)s)
            .FirstOrDefault(s => string.Equals(s.ToString(), text, StringComparison.OrdinalIgnoreCase)) is { } found
            ? found
            : null;
    }

    private static Dictionary<string, string[]> FieldErrorMap(JsonElement body)
    {
        var map = new Dictionary<string, string[]>();
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("errors", out var errors)
            || errors.ValueKind != JsonValueKind.Object)
            return map;

        foreach (var field in errors.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Array))
            map[field.Name] = [.. field.Value.EnumerateArray().Select(m => m.ToString())];
        return map;
    }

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
