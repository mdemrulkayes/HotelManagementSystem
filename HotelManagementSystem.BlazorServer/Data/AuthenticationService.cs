using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Data;

public class AuthenticationService(HttpClient client, ProtectedSessionStorage sessionStorage,
    ILogger<AuthenticationService> logger) : IAuthenticationService
{
    private const string UserKey = "UserDetails";
    private const string LoggedInKey = "IsLoggedIn";

    public UserDTO? User { get; private set; }
    public bool IsLoggedIn { get; private set; }

    public async Task Logout()
    {
        User = null;
        IsLoggedIn = false;
        await sessionStorage.DeleteAsync(LoggedInKey);
        await sessionStorage.DeleteAsync(UserKey);
    }

    public async Task<UserDTO> SignIn(AuthenticationDTO model)
    {
        var user = await PostAsync<UserDTO>("account/signin", model);
        await sessionStorage.SetAsync(UserKey, user);
        await sessionStorage.SetAsync(LoggedInKey, true);
        User = user;
        IsLoggedIn = true;
        return user;
    }

    public Task<SuccessModel> SignUp(UserRequestDTO model) => PostAsync<SuccessModel>("account/signup", model);

    public Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model) =>
        PostAsync<SuccessModel>("account/SendResetPasswordLink", model);

    public Task<SuccessModel> ResetPassword(PasswordResetDTO model) =>
        PostAsync<SuccessModel>("account/ResetPassword", model);

    public Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model) =>
        PostAsync<SuccessModel>("account/ConfirmEmail", model);

    public async Task Initialize()
    {
        try
        {
            User = (await sessionStorage.GetAsync<UserDTO>(UserKey)).Value;
            IsLoggedIn = (await sessionStorage.GetAsync<bool>(LoggedInKey)).Value;
        }
        catch (CryptographicException)
        {
            // Stored under a data protection key that is gone: the same as signed out.
            await Logout();
        }
    }

    public async Task<bool> IsUserAuthorized()
    {
        if (User == null)
            await Initialize();

        return IsLoggedIn && User?.Role is "Admin" or "Developer";
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        try
        {
            using var response = await client.PostAsJsonAsync(path, body);
            if (!response.IsSuccessStatusCode)
                throw await FailureAsync(path, response);

            return await response.Content.ReadFromJsonAsync<T>() ?? throw new JsonException("Empty response.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException
            or NotSupportedException)
        {
            throw new AccountException(Failures.Text, Failures.Report(logger, e, $"calling {path}"));
        }
    }

    private async Task<AccountException> FailureAsync(string path, HttpResponseMessage response)
    {
        JsonElement body = default;
        try
        {
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            // Not JSON: the status alone decides.
        }

        var referenceId = Text(body, "referenceId");
        if ((int)response.StatusCode >= (int)HttpStatusCode.InternalServerError)
        {
            logger.LogError("The API answered {Status} to {Path}, reference {ReferenceId}",
                (int)response.StatusCode, path, referenceId);
            return new AccountException(Failures.Text, referenceId);
        }

        var message = Text(body, "detail") ?? Text(body, "errorMessage") ?? FieldErrors(body) ?? "The request was refused.";
        // Several rule messages arrive joined with an HTML break.
        return new AccountException(string.Join('\n', message.Split("</br />", StringSplitOptions.RemoveEmptyEntries)),
            referenceId);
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
