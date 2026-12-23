using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Business.Core;
using Common.Contracts.Rooms;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace HotelManagementSystem.BlazorServer.Pages.HotelRoom;

/// <summary>Owns its repository, and so its database context: a circuit-wide one would show stale rooms.</summary>
public class IndexBase : OwningComponentBase
{
    private IHotelRepository _repository = default!;
    private bool _focusHeading;

    [Inject]
    private AuthenticationStateProvider Authentication { get; set; } = default!;
    [Inject]
    private Notices Notices { get; set; } = default!;
    [Inject]
    private IJSRuntime Js { get; set; } = default!;
    [Inject]
    private ILogger<IndexBase> Logger { get; set; } = default!;

    protected IReadOnlyList<HotelRoomDTO>? Rooms { get; private set; }
    protected string Search { get; set; } = "";
    protected string? SuccessMessage { get; set; }
    protected string? ReferenceId { get; private set; }
    protected HotelRoomDTO? RoomToDelete { get; private set; }
    protected bool IsDeleting { get; private set; }
    protected string? DeleteError { get; private set; }

    protected IReadOnlyList<HotelRoomDTO> Filtered => (Rooms ?? [])
        .Where(room => room.Name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)
            || room.Details.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase))
        .ToList();

    protected static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture) + " USD";

    protected override async Task OnInitializedAsync()
    {
        // The route already refuses others; this keeps the data unread if the page is ever rendered elsewhere.
        if (await AdminAccess.ActorAsync(Authentication) is null) return;

        SuccessMessage = Notices.Take();
        _repository = ScopedServices.GetRequiredService<IHotelRepository>();
        await LoadAsync();
    }

    protected async Task LoadAsync()
    {
        ReferenceId = null;
        Rooms = null;
        try
        {
            Rooms = (await _repository.GetAllHotelRooms()).OrderBy(room => room.Name).ToList();
        }
        catch (Exception e)
        {
            ReferenceId = Failures.Report(Logger, e, "loading the rooms");
        }
    }

    protected void AskDelete(HotelRoomDTO room)
    {
        SuccessMessage = null;
        DeleteError = null;
        RoomToDelete = room;
    }

    protected void CancelDelete() => RoomToDelete = null;

    protected async Task ConfirmDeleteAsync()
    {
        if (IsDeleting || RoomToDelete is null) return;
        IsDeleting = true;
        DeleteError = null;
        try
        {
            if (await AdminAccess.ActorAsync(Authentication) is not { } actor)
            {
                RoomToDelete = null;
                IsDeleting = false;
                return;
            }

            await _repository.DeleteHotelRoom(RoomToDelete.Id, actor.UserId);
            RoomToDelete = null;
            SuccessMessage = "Hotel Room Deleted successfully";
            await LoadAsync();
            _focusHeading = true;
        }
        catch (Exception e)
        {
            DeleteError = $"{Failures.Text} Reference: {Failures.Report(Logger, e, "deleting a room")}";
        }
        IsDeleting = false;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_focusHeading) return;
        _focusHeading = false;

        // The button that opened the dialog is gone with its row.
        try
        {
            await using var module = await Js.InvokeAsync<IJSObjectReference>(
                "import", "./_content/HotelManagementSystem.Components/js/hms.js");
            await module.InvokeVoidAsync("focusById", "page-title");
        }
        catch (JSDisconnectedException)
        {
            // The circuit is already gone.
        }
    }
}
