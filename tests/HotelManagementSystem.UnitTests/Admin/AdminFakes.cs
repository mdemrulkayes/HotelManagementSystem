using System.Security.Claims;
using Business.Accounts;
using Business.Core;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.AspNetCore.Components.Authorization;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components.Forms;

namespace HotelManagementSystem.UnitTests.Admin;

/// <summary>The identity of the circuit, as the sign-in of the real site would build it.</summary>
internal sealed class FakeState : AuthenticationStateProvider
{
    private ClaimsPrincipal _user = Principal(AppRoles.Admin);

    public static ClaimsPrincipal Anonymous => new(new ClaimsIdentity());

    public static ClaimsPrincipal Principal(string role, LinkStatus status = LinkStatus.Ok) =>
        AccountClaims.Apply(new ClaimsPrincipal(new ClaimsIdentity([], "test")), new AccountResolution("test", status,
            status == LinkStatus.Ok ? new Actor("user-1", "Ada Admin", new HashSet<string> { role }) : null,
            "Ada Admin", "ada@example.test"));

    public void SignIn(ClaimsPrincipal user)
    {
        _user = user;
        NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(user)));
    }

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(_user));
}

internal sealed class FakeAccounts : IAccountService
{
    public string? Phone { get; private set; }
    public string? AccountUrl { get; set; } = "https://provider.test/account";
    public Exception? Failure { get; set; }

    public Task<Me> GetAsync(AccountResolution account, CancellationToken ct) => Failure is null
        ? Task.FromResult(new Me(account.Name, account.Email, Phone, [], account.LinkStatus, account.ProviderKey,
            "Test Provider", AccountUrl))
        : throw Failure;

    public Task<Me> UpdatePhoneAsync(AccountResolution account, string? phone, CancellationToken ct)
    {
        if (phone == "abc")
            throw new AppException(ErrorCodes.ValidationFailed, "Use 5 to 32 digits, spaces or + - ( ) .");

        Phone = phone;
        return GetAsync(account, ct);
    }

    public Task<AccountResolution> ResolveAsync(string providerKey, ClaimsPrincipal principal, CancellationToken ct) =>
        throw new NotSupportedException();
}

internal sealed class FakeRooms : IHotelRepository, IHotelImagesRepository
{
    public List<HotelRoomDTO> Rooms { get; } = [];
    public List<HotelRoomImage> Images { get; } = [];
    public Exception? Failure { get; set; }

    private T Run<T>(Func<T> action) => Failure is null ? action() : throw Failure;

    public Task<IEnumerable<HotelRoomDTO>> GetAllHotelRooms() =>
        Task.FromResult(Run<IEnumerable<HotelRoomDTO>>(() => Rooms.Where(r => !r.IsDeleted).ToList()));

    public Task<HotelRoomDTO?> GetHotelRoom(int roomId) =>
        Task.FromResult(Run(() => Rooms.FirstOrDefault(r => r.Id == roomId && r.IsActive)));

    public Task<HotelRoomDTO?> IsSameNameRoomAlreadyExists(string name) =>
        Task.FromResult(Rooms.FirstOrDefault(r => r.Name == name));

    public Task<int> DeleteHotelRoom(int roomId, string userId) =>
        Task.FromResult(Run(() => Rooms.RemoveAll(r => r.Id == roomId)));

    public Task<HotelRoomDTO> CreateHotelRoom(HotelRoomRequestDTO hotelRoom) => Task.FromResult(Run(() =>
    {
        var room = new HotelRoomDTO { Id = 100, Name = hotelRoom.Name };
        Rooms.Add(room);
        return room;
    }));

    public Task<HotelRoomDTO> UpdateHotelRoom(int roomId, HotelRoomRequestDTO hotelRoom) =>
        Task.FromResult(Run(() => Rooms.Single(r => r.Id == roomId)));

    public Task<bool> MarkAsBooked(int roomId) => Task.FromResult(true);

    public Task<int> CreateHotelRoomImage(HotelRoomImage image)
    {
        Images.Add(image);
        return Task.FromResult(1);
    }

    public Task<int> DeleteHotelImageByHotelRoomId(int roomId) => Task.FromResult(Images.RemoveAll(i => i.RoomId == roomId));
    public Task<int> DeleteHotelImageByImageId(int id) => Task.FromResult(Images.RemoveAll(i => i.Id == id));

    public Task<IEnumerable<HotelRoomImage>> GetHotelRoomImages(int roomId) =>
        Task.FromResult<IEnumerable<HotelRoomImage>>(Images.Where(i => i.RoomId == roomId).ToList());
}

internal sealed class FakeFiles : IFileUpload
{
    public List<string> Deleted { get; } = [];

    public Task<string> UploadFile(IBrowserFile file, CancellationToken cancellationToken = default) =>
        file.Name.EndsWith(".txt", StringComparison.Ordinal)
            ? throw new ImageRejectedException("Only .jpg, .jpeg and .png files can be uploaded.")
            : Task.FromResult($"http://admin.test/RoomImages/{file.Name}");

    public bool DeleteFile(string imageUrl)
    {
        Deleted.Add(imageUrl);
        return true;
    }
}

internal sealed class BrowserFile(string name, byte[] content, long? claimedSize = null) : IBrowserFile
{
    public string Name => name;
    public long Size => claimedSize ?? content.Length;
    public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
    public string ContentType => "image/png";

    public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
        content.Length <= maxAllowedSize
            ? new MemoryStream(content, writable: false)
            : throw new IOException("Too large.");
}
