using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Business.Core;
using Business.Rooms;
using Common.Contracts.Rooms;
using DataAccess.Data;
using HotelManagementSystem.BlazorServer.Hosting;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HotelManagementSystem.BlazorServer.Pages.HotelRoom;

/// <summary>Owns its repositories, and so its database context: a circuit-wide one would edit stale rooms.</summary>
public class CreateEditBase : OwningComponentBase
{
    private const int MaxFilesAtOnce = 10;
    private const string DuplicateName = "Hotel Room name is already exists.";

    private readonly List<string> _removed = [];
    private IHotelRepository _rooms = default!;
    private IHotelImagesRepository _images = default!;
    private bool _authorized;

    [Parameter]
    public int? Id { get; set; }

    [Inject]
    private IFileUpload FileUpload { get; set; } = default!;
    [Inject]
    private AuthenticationStateProvider Authentication { get; set; } = default!;
    [Inject]
    private NavigationManager NavigationManager { get; set; } = default!;
    [Inject]
    private Notices Notices { get; set; } = default!;
    [Inject]
    private ILogger<CreateEditBase> Logger { get; set; } = default!;

    protected HotelRoomRequestDTO? Model { get; private set; }
    protected bool IsNew => Id is null;
    protected string Heading => IsNew ? "Create hotel room" : "Update hotel room";
    protected bool IsNotFound { get; private set; }
    protected string? LoadReferenceId { get; private set; }
    protected bool IsSaving { get; private set; }
    protected bool IsUploading { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string? ReferenceId { get; private set; }
    protected List<string> UploadErrors { get; } = [];
    protected string? UploadReferenceId { get; private set; }
    protected IReadOnlyList<string> Photos => Model?.ImageUrls ?? [];

    protected override async Task OnInitializedAsync()
    {
        // The route already refuses others; this keeps the data unread if the page is ever rendered elsewhere.
        _authorized = await AdminAccess.ActorAsync(Authentication) is not null;
        if (!_authorized) return;

        _rooms = ScopedServices.GetRequiredService<IHotelRepository>();
        _images = ScopedServices.GetRequiredService<IHotelImagesRepository>();
        await LoadAsync();
    }

    protected async Task LoadAsync()
    {
        IsNotFound = false;
        LoadReferenceId = ErrorMessage = ReferenceId = null;
        Model = null;
        _removed.Clear();
        UploadErrors.Clear();

        if (Id is not { } id)
        {
            Model = new HotelRoomRequestDTO { ImageUrls = [] };
            return;
        }

        try
        {
            var room = await _rooms.GetHotelRoom(id);
            if (room is null || room.IsDeleted)
            {
                IsNotFound = true;
                return;
            }

            var model = room.ToRequest();
            model.ImageUrls = room.HotelRoomImages?.Select(x => x.RoomImageUrl).OfType<string>().ToList() ?? [];
            Model = model;
        }
        catch (Exception e)
        {
            LoadReferenceId = Failures.Report(Logger, e, "loading a room");
        }
    }

    protected async Task SaveAsync()
    {
        if (!_authorized || IsSaving || IsUploading || Model is null || Photos.Count == 0) return;
        IsSaving = true;
        ErrorMessage = ReferenceId = null;
        try
        {
            if (await AdminAccess.ActorAsync(Authentication) is not { } actor)
            {
                IsSaving = false;
                return;
            }

            var sameName = await _rooms.IsSameNameRoomAlreadyExists(Model.Name);
            if (sameName is not null && sameName.Id != Model.Id)
            {
                ErrorMessage = DuplicateName;
                IsSaving = false;
                return;
            }

            Model.UserId = actor.UserId;
            if (IsNew)
            {
                var created = await _rooms.CreateHotelRoom(Model);
                await AddImagesAsync(created.Id);
                Notices.Success("Hotel Room created successfully.");
            }
            else
            {
                await _rooms.UpdateHotelRoom(Model.Id, Model);
                await _images.DeleteHotelImageByHotelRoomId(Model.Id);
                await AddImagesAsync(Model.Id);
                Notices.Success("Hotel Room updated successfully");
                // Files go only once the room no longer refers to them.
                _removed.ForEach(DeleteFile);
            }

            NavigationManager.NavigateTo("hotel-rooms");
        }
        catch (Exception e)
        {
            ReferenceId = Failures.Report(Logger, e, "saving a room");
            ErrorMessage = Failures.Text;
            IsSaving = false;
        }
    }

    protected async Task HandleImageUploadAsync(InputFileChangeEventArgs args)
    {
        if (!_authorized || IsUploading || Model is null) return;
        UploadErrors.Clear();
        UploadReferenceId = null;
        if (args.FileCount > MaxFilesAtOnce)
        {
            UploadErrors.Add($"Choose at most {MaxFilesAtOnce} photos at a time.");
            return;
        }

        IsUploading = true;
        foreach (var file in args.GetMultipleFiles(MaxFilesAtOnce))
        {
            try
            {
                var url = await FileUpload.UploadFile(file);
                (Model.ImageUrls ??= []).Add(url);
            }
            catch (ImageRejectedException e)
            {
                UploadErrors.Add($"{file.Name}: {e.Message}");
            }
            catch (Exception e)
            {
                UploadReferenceId = Failures.Report(Logger, e, "storing a room photo");
                UploadErrors.Add($"{file.Name}: {Failures.Text}");
            }
            StateHasChanged();
        }
        IsUploading = false;
    }

    protected void DeletePhoto(string imageUrl)
    {
        if (Model?.ImageUrls?.Remove(imageUrl) != true) return;

        // A new room has not been saved, so nothing else refers to the file.
        if (IsNew)
            DeleteFile(imageUrl);
        else
            _removed.Add(imageUrl);
    }

    private void DeleteFile(string imageUrl)
    {
        try
        {
            FileUpload.DeleteFile(imageUrl);
        }
        catch (Exception e)
        {
            // An unreferenced file left on disk is harmless; the room is already right.
            Failures.Report(Logger, e, "deleting a room photo");
        }
    }

    private async Task AddImagesAsync(int roomId)
    {
        foreach (var url in Photos)
            await _images.CreateHotelRoomImage(new HotelRoomImage { RoomId = roomId, RoomImageUrl = url });
    }
}
