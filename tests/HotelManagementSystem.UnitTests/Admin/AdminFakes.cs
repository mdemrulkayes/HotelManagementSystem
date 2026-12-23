using System.Net;
using System.Text;
using Business.Core;
using Common.Contracts.Accounts;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using HotelManagementSystem.BlazorServer.Services;
using Microsoft.AspNetCore.Components.Forms;

namespace HotelManagementSystem.UnitTests.Admin;

internal sealed class FakeAuthentication : IAuthenticationService
{
    public UserDTO? User { get; set; }
    public bool IsLoggedIn { get; set; }
    public string SignInRole { get; set; } = "Admin";

    public static FakeAuthentication SignedIn() => new()
    {
        IsLoggedIn = true,
        User = new UserDTO { Id = "admin-1", Name = "Ada Admin", Role = "Admin" },
    };

    public Task<UserDTO> SignIn(AuthenticationDTO model)
    {
        User = new UserDTO { Id = "u1", Name = "Someone", Role = SignInRole };
        IsLoggedIn = true;
        return Task.FromResult(User);
    }

    public Task Logout()
    {
        User = null;
        IsLoggedIn = false;
        return Task.CompletedTask;
    }

    public Task Initialize() => Task.CompletedTask;
    public Task<bool> IsUserAuthorized() => Task.FromResult(IsLoggedIn && User?.Role is "Admin" or "Developer");
    public Task<SuccessModel> SignUp(UserRequestDTO model) => throw new NotSupportedException();
    public Task<SuccessModel> ForgotPassword(ForgotPasswordDTO model) => throw new NotSupportedException();
    public Task<SuccessModel> ResetPassword(PasswordResetDTO model) => throw new NotSupportedException();
    public Task<SuccessModel> ConfirmEmail(ConfirmEmailDTO model) => throw new NotSupportedException();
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

internal sealed class JsonHandler(HttpStatusCode status, string body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
}
