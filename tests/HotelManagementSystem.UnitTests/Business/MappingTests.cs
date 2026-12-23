using Business.Accounts;
using Business.Bookings;
using Business.Rooms;
using Common;
using Common.Contracts.Accounts;
using Common.Contracts.Bookings;
using Common.Contracts.Rooms;
using DataAccess.Data;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class MappingTests
{
    private static readonly DateTime Day = new(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);

    private static ApplicationUser StoredUser() => new()
    {
        Id = "u1",
        Name = "Ada",
        Email = "ada@example.test",
        UserName = "ada@example.test",
        PhoneNumber = "123",
        RefreshToken = "r1",
        UserType = UserType.FbUser,
        PasswordHash = "hash",
        SecurityStamp = "stamp",
        FbUserId = "fb1",
    };

    [Fact]
    public void A_user_is_shown_without_token_role_or_secrets()
    {
        var dto = StoredUser().ToDto();

        Assert.Equivalent(new UserDTO
        {
            Id = "u1",
            Name = "Ada",
            Email = "ada@example.test",
            PhoneNo = "123",
            RefreshToken = "r1",
            UserType = UserType.FbUser,
        }, dto, strict: true);
    }

    [Fact]
    public void A_sign_up_uses_the_email_as_user_name_and_keeps_the_password_out()
    {
        var user = new UserRequestDTO
        {
            Name = "Ada",
            Email = "ada@example.test",
            PhoneNo = "123",
            Password = "Secret1!",
            UserRole = "Admin",
        }.ToNewUser();

        Assert.Equal("ada@example.test", user.UserName);
        Assert.Equal("ada@example.test", user.Email);
        Assert.Equal("Ada", user.Name);
        Assert.Equal("123", user.PhoneNumber);
        Assert.Null(user.PasswordHash);
        Assert.False(user.IsDeleted);
    }

    [Fact]
    public void Updating_a_user_cannot_change_id_email_user_name_or_credentials()
    {
        var user = StoredUser();

        new UserDTO
        {
            Id = "other",
            Email = "other@example.test",
            Name = "Grace",
            PhoneNo = "456",
            RefreshToken = "r2",
            UserType = UserType.SystemUser,
        }.ApplyTo(user);

        Assert.Equal(("u1", "ada@example.test", "ada@example.test"), (user.Id, user.Email, user.UserName));
        Assert.Equal(("Grace", "456", "r2"), (user.Name, user.PhoneNumber, user.RefreshToken));
        Assert.Equal(UserType.SystemUser, user.UserType);
        Assert.Equal(("hash", "stamp", "fb1"), (user.PasswordHash, user.SecurityStamp, user.FbUserId));
    }

    private static HotelRoom StoredRoom() => new()
    {
        Id = 7,
        Name = "Blue",
        Occupancy = 2,
        RegularRate = 99.5m,
        Details = "Sea view",
        SqrFt = 300,
        IsActive = true,
        IsBooked = true,
        CreatedBy = "u1",
        CreatedDate = Day,
        UpdatedBy = "u2",
        UpdatedDate = Day.AddDays(1),
        HotelRoomImages = [new HotelRoomImage { Id = 3, RoomId = 7, RoomImageUrl = "http://x/a.jpg" }],
    };

    [Fact]
    public void A_room_keeps_its_fields_and_images()
    {
        var dto = StoredRoom().ToDto();

        Assert.Equal((7, "Blue", 2, 99.5m, "Sea view", 300m),
            (dto.Id, dto.Name, dto.Occupancy, dto.RegularRate, dto.Details, dto.SqrFt));
        Assert.Equal((true, true, false), (dto.IsActive, dto.IsBooked, dto.IsDeleted));
        Assert.Equal(("u1", Day, "u2", Day.AddDays(1)),
            (dto.CreatedBy, dto.CreatedDate, dto.UpdatedBy, dto.UpdatedDate));
        var image = Assert.Single(dto.HotelRoomImages!);
        Assert.Equal((3, 7, "http://x/a.jpg"), (image.Id, image.RoomId, image.RoomImageUrl));
    }

    [Fact]
    public void The_edit_form_gets_every_editable_field_of_a_room()
    {
        var form = StoredRoom().ToDto().ToRequest();

        Assert.Equivalent(new HotelRoomRequestDTO
        {
            Id = 7,
            Name = "Blue",
            Occupancy = 2,
            RegularRate = 99.5m,
            Details = "Sea view",
            SqrFt = 300,
            IsActive = true,
            IsBooked = true,
        }, form, strict: true);
    }

    [Fact]
    public void Saving_the_edit_form_leaves_id_history_and_images_alone()
    {
        var room = StoredRoom();

        new HotelRoomRequestDTO
        {
            Id = 99,
            Name = "Green",
            Occupancy = 4,
            RegularRate = 120,
            Details = "Garden",
            SqrFt = 400,
            IsActive = false,
            ImageUrls = ["http://x/b.jpg"],
            UserId = "u3",
        }.ApplyTo(room);

        Assert.Equal((7, "Green", 4, 120m, "Garden", 400m),
            (room.Id, room.Name, room.Occupancy, room.RegularRate, room.Details, room.SqrFt));
        // The form cannot release a booked room.
        Assert.Equal((false, true), (room.IsActive, room.IsBooked));
        Assert.Equal(("u1", Day), (room.CreatedBy, room.CreatedDate));
        Assert.Equal("http://x/a.jpg", Assert.Single(room.HotelRoomImages).RoomImageUrl);
    }

    [Fact]
    public void A_new_order_takes_no_id_and_is_never_already_paid()
    {
        var order = new RoomOrderDTO
        {
            Id = 55,
            UserId = "u1",
            StripeSessionId = "cs_1",
            CheckInDate = Day,
            CheckOutDate = Day.AddDays(2),
            TotalCost = 199,
            RoomId = 7,
            IsPaymentSuccessful = true,
            Name = "Ada",
            Email = "ada@example.test",
        }.ToNewOrder();

        Assert.Equal(0, order.Id);
        Assert.False(order.IsPaymentSuccessful);
        var shown = order.ToDto();
        Assert.Equal(("u1", "cs_1", Day, Day.AddDays(2)),
            (shown.UserId, shown.StripeSessionId, shown.CheckInDate, shown.CheckOutDate));
        Assert.Equal((199L, 7, "Ada", "ada@example.test"), (shown.TotalCost, shown.RoomId, shown.Name, shown.Email));
    }
}
