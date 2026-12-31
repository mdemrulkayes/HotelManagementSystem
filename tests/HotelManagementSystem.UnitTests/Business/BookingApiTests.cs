using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Business.Payments;
using Common.Contracts.Bookings;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using HotelManagementSystem.Api.Infrastructure.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingStatus = DataAccess.Data.BookingStatus;
using Contract = Common.Contracts.Bookings;

namespace HotelManagementSystem.UnitTests.Business;

/// <summary>E7, E9 and E11 over HTTP with the real host and a real database.</summary>
public sealed class BookingApiTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly In = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<(SqlDatabase Db, HotelRoom Room)> SetupAsync(decimal rate = 100, decimal tax = 10)
    {
        var database = await SqlDatabase.CreateAsync();
        var room = await CatalogData.RoomAsync(database, await CatalogData.HotelAsync(database, tax: tax),
            await CatalogData.TypeAsync(database), "Sea view", rate);
        return (database, room);
    }

    [Fact]
    public async Task Checkout_reads_only_room_dates_and_guests_and_the_price_and_person_come_from_the_server()
    {
        var (database, room) = await SetupAsync(120.50m, 10);
        await using var cleanup = database;
        var gateway = new FakePaymentGateway();
        await using var host = TestSignIn.Host(database.ConnectionString, s => s.AddSingleton<IPaymentGateway>(gateway));
        using var client = TestSignIn.Client(host, "guest-1");
        var body = """
            {"roomId":ROOM,"checkIn":"IN","checkOut":"OUT","guests":1,
             "userId":"someone-else","name":"Mallory","email":"m@x.test","total":1,"subtotal":1,"tax":0,"taxPercent":0,
             "nightlyRate":0.01,"status":"confirmed","isPaymentSuccessful":true,"paymentReceived":true,"id":1,
             "room":{"id":99,"regularRate":0.01,"isActive":false}}
            """.Replace("ROOM", room.Id.ToString()).Replace("IN", $"{In:yyyy-MM-dd}").Replace("OUT", $"{In.AddDays(3):yyyy-MM-dd}");

        var response = await client.PostAsync("/api/bookings", Body(body), Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<CheckoutResult>(Json, Token))!;
        Assert.False(result.Resumed);
        Assert.EndsWith($"/api/bookings/{result.BookingId}", response.Headers.Location!.ToString());
        await using var db = database.Context();
        var user = await db.Users.SingleAsync(Token);
        var stored = await db.Bookings.SingleAsync(Token);
        Assert.Equal(user.Id, stored.UserId);
        Assert.NotEqual("someone-else", stored.UserId);
        Assert.Equal((BookingStatus.Pending, 120.50m, 10m, 361.50m, 36.15m, 397.65m), (stored.Status, stored.NightlyRate,
            stored.TaxPercent, stored.Subtotal, stored.Tax, stored.Total));
        Assert.NotEqual("Mallory", stored.GuestName);
        Assert.Null(stored.PaymentReceivedUtc);
        Assert.Equal(39765, Assert.Single(gateway.Requests).AmountCents);
    }

    [Fact]
    public async Task Repeating_checkout_answers_200_with_the_same_hold_and_enums_are_camel_case_words()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString, s => s.AddSingleton<IPaymentGateway>(new FakePaymentGateway()));
        using var client = TestSignIn.Client(host, "guest-1");
        var json = $$"""{"roomId":{{room.Id}},"checkIn":"{{In:yyyy-MM-dd}}","checkOut":"{{In.AddDays(1):yyyy-MM-dd}}","guests":2}""";

        var first = await client.PostAsync("/api/bookings", Body(json), Token);
        var second = await client.PostAsync("/api/bookings", Body(json), Token);
        var read = await client.GetStringAsync($"/api/bookings/{(await first.Content.ReadFromJsonAsync<CheckoutResult>(Json, Token))!.BookingId}", Token);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        Assert.True((await second.Content.ReadFromJsonAsync<CheckoutResult>(Json, Token))!.Resumed);
        using var doc = JsonDocument.Parse(read);
        Assert.Equal("pending", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("none", doc.RootElement.GetProperty("refundState").GetString());
        Assert.Matches(@"^\d{4}-\d\d-\d\d$", doc.RootElement.GetProperty("checkIn").GetString()!);
    }

    [Fact]
    public async Task Without_a_registered_gateway_the_host_starts_and_checkout_is_503_payment_unavailable()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host, "guest-1");

        var response = await client.PostAsync("/api/bookings",
            Body($$"""{"roomId":{{room.Id}},"checkIn":"{{In:yyyy-MM-dd}}","checkOut":"{{In.AddDays(1):yyyy-MM-dd}}","guests":1}"""), Token);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(ErrorCodes.PaymentUnavailable, doc.RootElement.GetProperty("code").GetString());
        await using var db = database.Context();
        Assert.Equal(BookingStatus.Expired, (await db.Bookings.SingleAsync(Token)).Status);
    }

    [Fact]
    public async Task A_taken_room_is_409_room_unavailable_and_an_own_hold_for_other_dates_names_the_booking()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString, s => s.AddSingleton<IPaymentGateway>(new FakePaymentGateway()));
        using var one = TestSignIn.Client(host, "guest-1");
        using var two = TestSignIn.Client(host, "guest-2");
        string Stay(int from, int to) =>
            $$"""{"roomId":{{room.Id}},"checkIn":"{{In.AddDays(from):yyyy-MM-dd}}","checkOut":"{{In.AddDays(to):yyyy-MM-dd}}","guests":1}""";
        var held = (await (await one.PostAsync("/api/bookings", Body(Stay(0, 3)), Token)).Content
            .ReadFromJsonAsync<CheckoutResult>(Json, Token))!;

        var taken = await two.PostAsync("/api/bookings", Body(Stay(1, 2)), Token);
        var own = await one.PostAsync("/api/bookings", Body(Stay(2, 5)), Token);

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        using var takenDoc = JsonDocument.Parse(await taken.Content.ReadAsStringAsync(Token));
        Assert.Equal(ErrorCodes.RoomUnavailable, takenDoc.RootElement.GetProperty("code").GetString());
        Assert.False(takenDoc.RootElement.TryGetProperty("bookingId", out _));
        Assert.Equal(HttpStatusCode.Conflict, own.StatusCode);
        using var ownDoc = JsonDocument.Parse(await own.Content.ReadAsStringAsync(Token));
        Assert.Equal(ErrorCodes.OwnHoldExists, ownDoc.RootElement.GetProperty("code").GetString());
        Assert.Equal(held.BookingId, ownDoc.RootElement.GetProperty("bookingId").GetInt32());
    }

    [Theory]
    [InlineData("""{"roomId":1,"checkIn":"2020-01-01","checkOut":"2020-01-02","guests":1}""", "checkIn")]
    [InlineData("""{"roomId":1,"checkIn":"2099-01-01","guests":1}""", "checkOut")]
    [InlineData("""{"roomId":1,"checkIn":"2099-01-01","checkOut":"2099-01-02"}""", "guests")]
    [InlineData("""{"roomId":1,"checkIn":"2099-01-01","checkOut":"2099-03-02","guests":1}""", "checkOut")]
    public async Task A_bad_checkout_is_400_naming_the_field(string json, string field)
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString,
            s => s.AddSingleton<IPaymentGateway>(new FakePaymentGateway()));
        using var client = TestSignIn.Client(host, "guest-1");

        var response = await client.PostAsync("/api/bookings", Body(json.Replace("\"roomId\":1", $"\"roomId\":{room.Id}")), Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task A_booking_is_read_by_its_owner_only_and_the_endpoints_need_a_signed_in_guest()
    {
        var (database, room) = await SetupAsync();
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString, s => s.AddSingleton<IPaymentGateway>(new FakePaymentGateway()));
        using var owner = TestSignIn.Client(host, "guest-1");
        using var other = TestSignIn.Client(host, "guest-2");
        using var visitor = TestSignIn.Client(host);
        using var admin = TestSignIn.Client(host, "admin-9", "Admin");
        var id = (await (await owner.PostAsync("/api/bookings",
            Body($$"""{"roomId":{{room.Id}},"checkIn":"{{In:yyyy-MM-dd}}","checkOut":"{{In.AddDays(1):yyyy-MM-dd}}","guests":1}"""), Token))
            .Content.ReadFromJsonAsync<CheckoutResult>(Json, Token))!.BookingId;

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/bookings/{id}", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/bookings/{id}", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/bookings/99999", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"/api/bookings/{id}", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/bookings/{id}", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsync("/api/bookings", Body("{}"), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/api/bookings", Body("{}"), Token)).StatusCode);
    }

    [Fact]
    public async Task A_quote_is_read_over_http_and_search_without_dates_is_400()
    {
        var (database, room) = await SetupAsync(120.50m, 10);
        await using var cleanup = database;
        await using var host = TestSignIn.Host(database.ConnectionString);
        using var client = TestSignIn.Client(host, "guest-1");
        using var visitor = TestSignIn.Client(host);

        var quote = await client.GetFromJsonAsync<Quote>(
            $"/api/rooms/{room.Id}/quote?checkIn={In:yyyy-MM-dd}&checkOut={In.AddDays(3):yyyy-MM-dd}&guests=2", Json, Token);
        var missing = await client.GetAsync($"/api/rooms/{room.Id}/quote?guests=2", Token);
        var search = await visitor.GetAsync("/api/rooms", Token);
        var found = await visitor.GetFromJsonAsync<RoomSearchResult>(
            $"/api/rooms?checkIn={In:yyyy-MM-dd}&checkOut={In.AddDays(3):yyyy-MM-dd}&guests=2", Json, Token);

        Assert.Equal((397.65m, true), (quote!.Total, quote.Available));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, search.StatusCode);
        Assert.Equal(397.65m, Assert.Single(found!.Rooms.Items).Total);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"/api/rooms/{room.Id}/quote", Token)).StatusCode);
    }

    [Fact]
    public async Task The_error_body_carries_the_current_status_for_a_lost_race()
    {
        var services = new ServiceCollection().AddLogging().AddOptions().AddProblemDetails()
            .Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(_ => { }).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        var handler = new GlobalExceptionHandler(services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<GlobalExceptionHandler>>());

        await handler.TryHandleAsync(context, new global::Business.Shared.AppException(ErrorCodes.StatusChanged, "Changed.")
        {
            CurrentStatus = Contract.BookingStatus.CheckedIn,
        }, Token);

        context.Response.Body.Position = 0;
        using var doc = JsonDocument.Parse(context.Response.Body);
        Assert.Equal(409, context.Response.StatusCode);
        Assert.Equal("checkedIn", doc.RootElement.GetProperty("currentStatus").GetString());
        Assert.Equal(ErrorCodes.StatusChanged, doc.RootElement.GetProperty("code").GetString());
    }
}
