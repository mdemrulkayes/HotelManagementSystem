using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using HotelManagementSystem.UnitTests.Business;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace HotelManagementSystem.UnitTests.Reviews;

/// <summary>E8 and E15 over HTTP with the real host and a real database.</summary>
public sealed class ReviewApiTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<(SqlDatabase Db, HotelRoom Room)> SetupAsync()
    {
        var database = await SqlDatabase.CreateAsync();
        var room = await CatalogData.RoomAsync(database, await CatalogData.HotelAsync(database), await CatalogData.TypeAsync(database), "Sea view");
        return (database, room);
    }

    /// <summary>Signs the subject in once so that its account exists, and returns the account id.</summary>
    private static async Task<string> AccountAsync(HttpClient client, SqlDatabase database)
    {
        (await client.GetAsync("/api/me", Token)).EnsureSuccessStatusCode();
        await using var db = database.Context();
        return (await db.Users.SingleAsync(Token)).Id;
    }

    private static async Task<int> BookingAsync(SqlDatabase database, int roomId, string userId, BookingStatus status = BookingStatus.CheckedOut)
    {
        await using var db = database.Context();
        var booking = CatalogData.NewBooking(roomId, "cs_" + Guid.NewGuid().ToString("N"));
        booking.UserId = userId;
        booking.Status = status;
        booking.GuestName = "Ann Guest";
        booking.NightlyRate = 100;
        db.Bookings.Add(booking);
        await db.SaveChangesAsync(Token);
        return booking.Id;
    }

    [Fact]
    public async Task A_visitor_reads_the_reviews_of_a_room_and_only_the_documented_fields_leave()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host);
        using var guest = TestSignIn.Client(host, "guest-1");
        var user = await AccountAsync(guest, database);
        var booking = await BookingAsync(database, room.Id, user);
        var posted = await guest.PostAsync($"/api/bookings/{booking}/review", Body("""{"stars":4,"text":"<b>Nice</b> & quiet"}"""), Token);
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);

        var response = await client.GetAsync($"/api/rooms/{room.Id}/reviews", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        var root = doc.RootElement;
        Assert.Equal(["roomName", "averageRating", "reviewCount", "reviews"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["items", "page", "pageSize", "totalCount"], root.GetProperty("reviews").EnumerateObject().Select(p => p.Name));
        Assert.Equal(4.0, root.GetProperty("averageRating").GetDouble());
        Assert.Equal(1, root.GetProperty("reviewCount").GetInt32());
        var item = root.GetProperty("reviews").GetProperty("items")[0];
        Assert.Equal(["id", "firstName", "stars", "text", "date"], item.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Ann", item.GetProperty("firstName").GetString());
        // Stored as typed; the pages encode it when they show it.
        Assert.Equal("<b>Nice</b> & quiet", item.GetProperty("text").GetString());
        Assert.Matches(@"Z$", item.GetProperty("date").GetString()!);
        var raw = doc.RootElement.GetRawText();
        Assert.DoesNotContain("example.test", raw);
        Assert.DoesNotContain("Guest\"", raw);
    }

    [Fact]
    public async Task A_room_without_reviews_has_a_null_rating_and_an_unknown_room_or_a_page_below_one_is_refused()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host);

        using var empty = JsonDocument.Parse(await client.GetStringAsync($"/api/rooms/{room.Id}/reviews", Token));
        var missing = await client.GetAsync("/api/rooms/9999/reviews", Token);
        var bad = await client.GetAsync($"/api/rooms/{room.Id}/reviews?page=0", Token);

        Assert.Equal(JsonValueKind.Null, empty.RootElement.GetProperty("averageRating").ValueKind);
        Assert.Equal(0, empty.RootElement.GetProperty("reviewCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("\"code\":\"not_found\"", await missing.Content.ReadAsStringAsync(Token));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Posting_a_review_needs_a_signed_in_guest_and_an_admin_alone_is_refused()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var anonymous = TestSignIn.Client(host);
        using var admin = TestSignIn.Client(host, "admin-1", "Admin");
        var json = Body("""{"stars":5,"text":"Nice"}""");

        var visitor = await anonymous.PostAsync("/api/bookings/1/review", json, Token);
        var staff = await admin.PostAsync("/api/bookings/1/review", Body("""{"stars":5,"text":"Nice"}"""), Token);

        Assert.Equal(HttpStatusCode.Unauthorized, visitor.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        Assert.Contains("\"code\":\"forbidden\"", await staff.Content.ReadAsStringAsync(Token));
        Assert.Equal(0, await database.Context().Reviews.CountAsync(Token));
        Assert.NotEqual(0, room.Id);
    }

    [Fact]
    public async Task The_room_the_name_and_the_author_come_from_the_server_not_from_the_request()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        var other = await CatalogData.RoomAsync(database, await CatalogData.HotelAsync(database, "Other"), await CatalogData.TypeAsync(database, "Other"), "Other room");
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host, "guest-1");
        var booking = await BookingAsync(database, room.Id, await AccountAsync(client, database));

        var response = await client.PostAsync($"/api/bookings/{booking}/review", Body(
            $$"""{"stars":5,"text":"Nice","roomId":{{other.Id}},"bookingId":999,"firstName":"Mallory","userId":"x","isHidden":true,"createdUtc":"2000-01-01T00:00:00Z","id":77}"""), Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var item = (await response.Content.ReadFromJsonAsync<JsonElement>(Token));
        Assert.Equal("Ann", item.GetProperty("firstName").GetString());
        Assert.NotEqual(77, item.GetProperty("id").GetInt32());
        await using var db = database.Context();
        var stored = await db.Reviews.SingleAsync(Token);
        Assert.Equal((room.Id, booking, false, "Ann"), (stored.RoomId, stored.BookingId, stored.IsHidden, stored.FirstName));
        Assert.True(stored.CreatedUtc > new DateTime(2020, 1, 1));
    }

    [Fact]
    public async Task The_refusals_have_the_documented_statuses_and_codes()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host, "guest-1");
        var mine = await AccountAsync(client, database);
        var done = await BookingAsync(database, room.Id, mine);
        var open = await BookingAsync(database, room.Id, mine, BookingStatus.Confirmed);
        await using (var users = database.Context())
        {
            users.Users.Add(new ApplicationUser { Id = "stranger", UserName = "stranger", NormalizedUserName = "STRANGER" });
            await users.SaveChangesAsync(Token);
        }
        var theirs = await BookingAsync(database, room.Id, "stranger", BookingStatus.CheckedOut);
        const string ok = """{"stars":5,"text":"Nice"}""";

        var early = await client.PostAsync($"/api/bookings/{open}/review", Body(ok), Token);
        var stranger = await client.PostAsync($"/api/bookings/{theirs}/review", Body(ok), Token);
        var invalid = await client.PostAsync($"/api/bookings/{done}/review", Body("""{"stars":9,"text":""}"""), Token);
        var first = await client.PostAsync($"/api/bookings/{done}/review", Body(ok), Token);
        var second = await client.PostAsync($"/api/bookings/{done}/review", Body(ok), Token);
        var empty = await client.PostAsync($"/api/bookings/{done}/review", Body(""), Token);

        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("\"code\":\"not_allowed\"", await early.Content.ReadAsStringAsync(Token));
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync(Token)).RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("stars", out _) && errors.TryGetProperty("text", out _));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("\"code\":\"already_reviewed\"", await second.Content.ReadAsStringAsync(Token));
        Assert.True(empty.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task A_hidden_review_leaves_the_public_answer_and_my_bookings_show_the_review_state()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host, "guest-1");
        using var visitor = TestSignIn.Client(host);
        var booking = await BookingAsync(database, room.Id, await AccountAsync(client, database));
        var before = JsonDocument.Parse(await client.GetStringAsync("/api/bookings", Token)).RootElement.GetProperty("items")[0];
        await client.PostAsync($"/api/bookings/{booking}/review", Body("""{"stars":3,"text":"Fine"}"""), Token);
        await using (var db = database.Context())
            await db.Reviews.ExecuteUpdateAsync(s => s.SetProperty(r => r.IsHidden, true), Token);

        var after = JsonDocument.Parse(await client.GetStringAsync("/api/bookings", Token)).RootElement.GetProperty("items")[0];
        var publicView = JsonDocument.Parse(await visitor.GetStringAsync($"/api/rooms/{room.Id}/reviews", Token)).RootElement;

        Assert.True(before.GetProperty("canReview").GetBoolean());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("reviewStars").ValueKind);
        Assert.False(after.GetProperty("canReview").GetBoolean());
        Assert.Equal(3, after.GetProperty("reviewStars").GetInt32());
        Assert.Equal(0, publicView.GetProperty("reviewCount").GetInt32());
        Assert.Empty(publicView.GetProperty("reviews").GetProperty("items").EnumerateArray());
    }
}
