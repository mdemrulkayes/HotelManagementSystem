using System;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using HotelManagementSystem.BlazorServer.Hosting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Services;

/// <summary>How a call of a service ended. A refusal carries the service's own text; anything else only a reference id.</summary>
public sealed record CallResult(AppException? Refusal, string? ReferenceId, bool NoAccess = false)
{
    public static readonly CallResult Done = new(null, null);

    public bool Ok => Refusal is null && ReferenceId is null && !NoAccess;

    /// <summary>Text for people. Never exception text.</summary>
    public string Message => Refusal?.Message ?? (NoAccess ? "Your session no longer allows this." : Failures.Text);
}

/// <summary>
/// Calls a service as the person of the current session. The session is asked again for every call, because it can end
/// or lose its role while a page is open.
/// </summary>
public static class AdminCalls
{
    public static async Task<CallResult> RunAsync(AuthenticationStateProvider state, ILogger logger, string action,
        Func<Business.Shared.Actor, Task> call, CancellationToken leaving)
    {
        if (await AdminAccess.ActorAsync(state) is not { } actor)
            return new CallResult(null, null, NoAccess: true);

        try
        {
            await call(actor);
            return CallResult.Done;
        }
        catch (AppException e)
        {
            return new CallResult(e, null);
        }
        catch (OperationCanceledException) when (leaving.IsCancellationRequested)
        {
            return new CallResult(null, null, NoAccess: true);
        }
        catch (Exception e)
        {
            return new CallResult(null, Failures.Report(logger, e, action));
        }
    }

    public static async Task<(T? Value, CallResult Result)> QueryAsync<T>(AuthenticationStateProvider state, ILogger logger,
        string action, Func<Business.Shared.Actor, Task<T>> call, CancellationToken leaving)
    {
        T? value = default;
        var result = await RunAsync(state, logger, action, async actor => value = await call(actor), leaving);
        return (value, result);
    }
}
