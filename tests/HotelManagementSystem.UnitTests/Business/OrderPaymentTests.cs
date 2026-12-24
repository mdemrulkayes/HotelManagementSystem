using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Business.Bookings;
using Common.Contracts.Bookings;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Stripe;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class OrderPaymentTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_takes_guest_and_price_from_the_server()
    {
        await using var shop = await Shop.OpenAsync();

        var order = await shop.OrderAsync(shop.Ann, "cs_1", userId: "someone-else", total: 1);

        Assert.Equal(("ann", "ann@example.test"), (order.GetProperty("name").GetString(), order.GetProperty("email").GetString()));
        Assert.Equal(200, order.GetProperty("totalCost").GetInt64());
        Assert.False(order.GetProperty("isPaymentSuccessful").GetBoolean());
        await using var db = shop.Database.Context();
        var stored = await db.Bookings.SingleAsync(Token);
        Assert.Equal(await db.Users.Where(u => u.Email == "ann@example.test").Select(u => u.Id).SingleAsync(Token),
            stored.UserId);
    }

    [Fact]
    public async Task A_paid_session_of_this_order_marks_it_paid_and_the_room_booked_once()
    {
        await using var shop = await Shop.OpenAsync();
        var id = await shop.PaidOrderAsync("cs_1");

        var first = await shop.VerifyAsync(shop.Ann, id);
        shop.Sessions.Clear();
        var second = await shop.VerifyAsync(shop.Ann, id);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        await using var db = shop.Database.Context();
        var booking = await db.Bookings.SingleAsync(Token);
        Assert.NotNull(booking.PaymentReceivedUtc);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
    }

    [Theory]
    [InlineData("unpaid")]
    [InlineData("amount")]
    [InlineData("currency")]
    [InlineData("caller")]
    [InlineData("missing")]
    public async Task Anything_less_changes_nothing(string flaw)
    {
        await using var shop = await Shop.OpenAsync();
        var id = await shop.PaidOrderAsync("cs_1");
        var paid = shop.Sessions["cs_1"];
        if (flaw == "missing")
            shop.Sessions.Clear();
        else
            shop.Sessions["cs_1"] = flaw switch
            {
                "unpaid" => paid with { PaymentStatus = "unpaid" },
                "amount" => paid with { AmountTotal = 100 },
                "currency" => paid with { Currency = "eur" },
                _ => paid with { ClientReferenceId = "someone-else" },
            };

        var response = await shop.VerifyAsync(shop.Ann, id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await shop.AssertUnpaidAsync();
    }

    [Fact]
    public async Task Another_guest_cannot_verify_or_learn_of_the_order()
    {
        await using var shop = await Shop.OpenAsync();
        var id = await shop.PaidOrderAsync("cs_1");

        var response = await shop.VerifyAsync(shop.Bob, id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await shop.AssertUnpaidAsync();
    }

    [Fact]
    public async Task One_payment_cannot_pay_a_second_order()
    {
        await using var shop = await Shop.OpenAsync();
        var first = await shop.PaidOrderAsync("cs_1");
        var second = (await shop.OrderAsync(shop.Ann, "cs_1")).GetProperty("id").GetInt32();

        var refused = await shop.VerifyAsync(shop.Ann, second);
        var accepted = await shop.VerifyAsync(shop.Ann, first);

        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.OK), (refused.StatusCode, accepted.StatusCode));
    }

    [Fact]
    public async Task Squatting_a_session_id_does_not_block_its_owner()
    {
        await using var shop = await Shop.OpenAsync();
        await shop.OrderAsync(shop.Bob, "cs_1");
        var id = await shop.PaidOrderAsync("cs_1");

        Assert.Equal(HttpStatusCode.OK, (await shop.VerifyAsync(shop.Ann, id)).StatusCode);
    }

    [Fact]
    public async Task A_stay_without_a_night_and_an_unknown_room_are_refused()
    {
        await using var shop = await Shop.OpenAsync();

        var noNight = await shop.Ann.PostAsJsonAsync("/api/roomorder", shop.Order("cs_1", nights: 0), Token);
        var noRoom = await shop.Ann.PostAsJsonAsync("/api/roomorder", shop.Order("cs_1", roomId: 999), Token);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.NotFound), (noNight.StatusCode, noRoom.StatusCode));
    }

    [Fact]
    public async Task A_checkout_session_is_opened_for_the_caller_and_read_back()
    {
        await using var host = TestSignIn.Host(overrides: ("Stripe:ApiKey", "dummy-stripe-key"));
        using var client = TestSignIn.Client(host, "guest-1");
        var stripe = new FakeStripe();
        var original = StripeConfiguration.StripeClient;
        StripeConfiguration.StripeClient = new StripeClient("dummy-stripe-key",
            httpClient: new SystemNetHttpClient(new HttpClient(stripe), maxNetworkRetries: 0));
        try
        {
            var created = await client.PostAsJsonAsync("/api/stripepayment",
                new StripePaymentDTO { ProductName = "Room", Amount = 10 }, Token);
            await using var scope = host.Services.CreateAsyncScope();
            var reader = scope.ServiceProvider.GetRequiredService<ICheckoutSessionReader>();
            var session = await reader.GetAsync("cs_1", Token);
            var missing = await reader.GetAsync("cs_missing", Token);

            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            Assert.Contains("client_reference_id=guest-1", stripe.Posted);
            Assert.Equal(new CheckoutSessionState("cs_1", "guest-1", "paid", 1000, "usd"), session);
            Assert.Null(missing);
        }
        finally
        {
            StripeConfiguration.StripeClient = original;
        }
    }

    private sealed class FakeStripe : HttpMessageHandler
    {
        public string Posted { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                Posted += await request.Content.ReadAsStringAsync(cancellationToken);

            var missing = request.RequestUri!.AbsolutePath.EndsWith("cs_missing", StringComparison.Ordinal);
            var body = missing
                ? """{"error":{"type":"invalid_request_error","code":"resource_missing"}}"""
                : """{"id":"cs_1","object":"checkout.session","url":"https://pay.example.test","client_reference_id":"guest-1","payment_status":"paid","amount_total":1000,"currency":"usd"}""";
            return new HttpResponseMessage(missing ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    /// <summary>The API on a real database with one room of 100 a night and two signed-in guests.</summary>
    private sealed class Shop : IAsyncDisposable, ICheckoutSessionReader
    {
        public required SqlDatabase Database { get; init; }
        public Dictionary<string, CheckoutSessionState> Sessions { get; } = new(StringComparer.Ordinal);
        public HttpClient Ann { get; private set; } = null!;
        public HttpClient Bob { get; private set; } = null!;
        private IAsyncDisposable _host = null!;
        private int _roomId;

        public static async Task<Shop> OpenAsync()
        {
            var shop = new Shop { Database = await SqlDatabase.CreateAsync() };
            await using (var db = shop.Database.Context())
            {
                var room = new HotelRoom
                {
                    Name = "Blue", NormalizedName = "BLUE", Details = "d", Occupancy = 2, RegularRate = 100, SqrFt = 1,
                    Hotel = new Hotel { Name = "H", NormalizedName = "H" },
                    RoomType = new RoomType { Name = "Standard", NormalizedName = "STANDARD" },
                };
                db.HotelRooms.Add(room);
                await db.SaveChangesAsync(Token);
                shop._roomId = room.Id;
            }

            var host = TestSignIn.Host(shop.Database.ConnectionString,
                services => services.AddSingleton<ICheckoutSessionReader>(shop));
            shop._host = host;
            shop.Ann = TestSignIn.Client(host, "ann");
            shop.Bob = TestSignIn.Client(host, "bob");
            return shop;
        }

        public Task<CheckoutSessionState?> GetAsync(string sessionId, CancellationToken ct) =>
            Task.FromResult(Sessions.GetValueOrDefault(sessionId));

        public RoomOrderDTO Order(string sessionId, int nights = 2, int? roomId = null) => new()
        {
            StripeSessionId = sessionId,
            CheckInDate = new DateTime(2027, 5, 1),
            CheckOutDate = new DateTime(2027, 5, 1).AddDays(nights),
            RoomId = roomId ?? _roomId,
            Name = "Typed",
            Email = "typed@example.test",
        };

        public async Task<JsonElement> OrderAsync(HttpClient guest, string sessionId, string userId = "",
            long total = 0)
        {
            var order = Order(sessionId);
            order.UserId = userId;
            order.TotalCost = total;
            order.IsPaymentSuccessful = true;
            var response = await guest.PostAsJsonAsync("/api/roomorder", order, Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        }

        /// <summary>Ann's order with a session that Stripe reports as paid for it.</summary>
        public async Task<int> PaidOrderAsync(string sessionId)
        {
            var id = (await OrderAsync(Ann, sessionId)).GetProperty("id").GetInt32();
            await using var db = Database.Context();
            var userId = await db.Bookings.Where(o => o.Id == id).Select(o => o.UserId!).SingleAsync(Token);
            Sessions[sessionId] = new CheckoutSessionState(sessionId, userId, "paid", 20_000, "usd");
            return id;
        }

        public Task<HttpResponseMessage> VerifyAsync(HttpClient guest, int id) =>
            guest.PostAsync($"/api/roomorder/{id}/verify", null, Token);

        public async Task AssertUnpaidAsync()
        {
            await using var db = Database.Context();
            Assert.DoesNotContain(await db.Bookings.ToListAsync(Token), o => o.PaymentReceivedUtc is not null);
            Assert.All(await db.Bookings.ToListAsync(Token), o => Assert.Equal(BookingStatus.Pending, o.Status));
        }

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await Database.DisposeAsync();
        }
    }
}
