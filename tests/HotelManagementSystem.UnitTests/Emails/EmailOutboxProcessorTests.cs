using Business.Shared.Emails;
using DataAccess.Data;
using HotelManagementSystem.Api.Infrastructure.Email;
using HotelManagementSystem.Api.Workers;
using HotelManagementSystem.UnitTests.Business;
using HotelManagementSystem.UnitTests.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using EmailMessage = DataAccess.Data.EmailMessage;
using SentMessage = HotelManagementSystem.Api.Infrastructure.Email.EmailMessage;

namespace HotelManagementSystem.UnitTests.Emails;

/// <summary>The outbox and its worker on a real SQL Server (architecture 6.7; AC-EM-01 to AC-EM-03).</summary>
public sealed class EmailOutboxProcessorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static EmailOutboxProcessor Processor(LifecycleShop shop, IEmailSender sender) =>
        new(shop.Database.Factory(), sender, shop.Clock, NullLogger<EmailOutboxProcessor>.Instance);

    private static async Task<int> QueueAsync(LifecycleShop shop, int bookingId, EmailKind kind = EmailKind.Confirmation)
    {
        await using var db = shop.Database.Context();
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId, Token);
        EmailOutbox.Queue(db, booking, kind, BookingShop.Now.UtcDateTime);
        await db.SaveChangesAsync(Token);
        return await db.EmailMessages.Where(e => e.BookingId == bookingId && e.Kind == kind).Select(e => e.Id).SingleAsync(Token);
    }

    private static async Task<EmailMessage> RowAsync(LifecycleShop shop, int id)
    {
        await using var db = shop.Database.Context();
        return await db.EmailMessages.AsNoTracking().SingleAsync(e => e.Id == id, Token);
    }

    [Fact]
    public async Task A_pending_message_is_sent_once_and_marked_sent_with_the_time()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender();
        var processor = Processor(shop, sender);

        var first = await processor.RunOnceAsync(Token);
        var second = await processor.RunOnceAsync(Token);

        Assert.Equal((1, 0), (first, second));
        var mail = Assert.Single(sender.Sent);
        Assert.Equal("ann@example.test", mail.To);
        Assert.Contains("confirmed", mail.Subject);
        Assert.Contains("200.00 USD", mail.TextBody);
        Assert.Contains("<td>Sea view</td>", mail.HtmlBody);
        var row = await RowAsync(shop, id);
        Assert.Equal((EmailStatus.Sent, 0, null, null), (row.Status, row.Tries, row.NextTryUtc, row.LastError));
        Assert.Equal(BookingShop.Now.UtcDateTime, row.SentUtc);
    }

    [Fact]
    public async Task A_cancellation_of_a_refunded_booking_uses_the_refund_wording()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var refunded = await shop.AddAsync(BookingStatus.Cancelled, refund: RefundState.Pending);
        var free = await shop.AddAsync(BookingStatus.Cancelled, paid: false);
        await QueueAsync(shop, refunded, EmailKind.Cancellation);
        await QueueAsync(shop, free, EmailKind.Cancellation);
        var sender = new CapturingEmailSender();

        await Processor(shop, sender).RunOnceAsync(Token);

        Assert.Equal(1, sender.Sent.Count(m => m.TextBody!.Contains("A full refund of 220.00 USD")));
        Assert.Equal(1, sender.Sent.Count(m => m.TextBody!.Contains("nothing to refund")));
    }

    [Fact]
    public async Task Two_workers_at_once_send_every_message_exactly_once()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var ids = new List<int>();
        for (var i = 0; i < 8; i++)
            ids.Add(await QueueAsync(shop, await shop.AddAsync()));
        var sender = new CapturingEmailSender { Behaviour = _ => Task.Delay(30, Token) };

        var results = await Task.WhenAll(Processor(shop, sender).RunOnceAsync(Token), Processor(shop, sender).RunOnceAsync(Token));

        Assert.Equal(8, results.Sum());
        Assert.Equal(8, sender.Sent.Select(m => m.Subject).Distinct().Count());
        Assert.Equal(8, sender.Calls);
        foreach (var id in ids)
            Assert.Equal(EmailStatus.Sent, (await RowAsync(shop, id)).Status);
    }

    [Fact]
    public async Task A_message_left_sending_by_a_crash_is_failed_as_outcome_unknown_after_the_lease_and_never_resent()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync());
        // The process died after claiming the row and before marking it sent.
        await using (var db = shop.Database.Context())
            await db.EmailMessages.ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, EmailStatus.Sending)
                .SetProperty(e => e.NextTryUtc, BookingShop.Now.UtcDateTime), Token);
        var sender = new CapturingEmailSender();
        var processor = Processor(shop, sender);

        shop.Clock.Set(BookingShop.Now.AddMinutes(1));
        await processor.RunOnceAsync(Token);
        Assert.Equal(EmailStatus.Sending, (await RowAsync(shop, id)).Status);

        shop.Clock.Set(BookingShop.Now.AddMinutes(3));
        await processor.RunOnceAsync(Token);
        shop.Clock.Set(BookingShop.Now.AddDays(1));
        await processor.RunOnceAsync(Token);

        var row = await RowAsync(shop, id);
        Assert.Equal(EmailStatus.Failed, row.Status);
        Assert.Equal(EmailOutboxProcessor.UnknownOutcome, row.LastError);
        Assert.Null(row.NextTryUtc);
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public async Task A_failed_send_is_tried_again_after_1_5_30_and_120_minutes_and_then_fails_for_good()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender { Behaviour = _ => throw new EmailDeliveryException("Email delivery failed (SocketException).") };
        var processor = Processor(shop, sender);
        var at = BookingShop.Now;

        TimeSpan[] waits = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await processor.RunOnceAsync(Token);
            var row = await RowAsync(shop, id);
            Assert.Equal((EmailStatus.Pending, attempt), (row.Status, row.Tries));
            Assert.Equal(at.UtcDateTime + waits[attempt - 1], row.NextTryUtc);

            // Not due yet: nothing is sent.
            shop.Clock.Set(at + waits[attempt - 1] - TimeSpan.FromSeconds(1));
            await processor.RunOnceAsync(Token);
            Assert.Equal(attempt, sender.Calls);

            at += waits[attempt - 1];
            shop.Clock.Set(at);
        }

        await processor.RunOnceAsync(Token);
        var failed = await RowAsync(shop, id);
        Assert.Equal((EmailStatus.Failed, 5, null), (failed.Status, failed.Tries, failed.NextTryUtc));
        Assert.Equal("Email delivery failed (SocketException).", failed.LastError);
        shop.Clock.Set(at.AddDays(5));
        await processor.RunOnceAsync(Token);
        Assert.Equal(5, sender.Calls);
    }

    [Fact]
    public async Task A_message_that_succeeds_after_a_failure_is_sent_and_its_error_is_cleared()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync());
        var fail = true;
        var sender = new CapturingEmailSender { Behaviour = _ => fail ? throw new EmailDeliveryException("down") : Task.CompletedTask };
        var processor = Processor(shop, sender);

        await processor.RunOnceAsync(Token);
        fail = false;
        shop.Clock.Set(BookingShop.Now.AddMinutes(1));
        await processor.RunOnceAsync(Token);

        var row = await RowAsync(shop, id);
        Assert.Equal((EmailStatus.Sent, 1, null), (row.Status, row.Tries, row.LastError));
    }

    [Fact]
    public async Task A_refusal_for_good_fails_at_once_without_retries()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender { Behaviour = _ => throw new EmailDeliveryException("Email delivery failed (SmtpCommandException, SMTP status 550).", permanent: true) };

        await Processor(shop, sender).RunOnceAsync(Token);

        var row = await RowAsync(shop, id);
        Assert.Equal((EmailStatus.Failed, 1, null), (row.Status, row.Tries, row.NextTryUtc));
        Assert.Contains("550", row.LastError);
    }

    [Fact]
    public async Task Without_a_mail_host_pending_rows_become_off_and_are_not_sent_when_a_host_is_set_later()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var before = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender { IsEnabled = false };
        var processor = Processor(shop, sender);

        await processor.RunOnceAsync(Token);
        sender.IsEnabled = true;
        var after = await QueueAsync(shop, await shop.AddAsync());
        await processor.RunOnceAsync(Token);
        await processor.RunOnceAsync(Token);

        var off = await RowAsync(shop, before);
        Assert.Equal((EmailStatus.Off, null), (off.Status, off.NextTryUtc));
        Assert.Equal(EmailStatus.Sent, (await RowAsync(shop, after)).Status);
        Assert.Single(sender.Sent);
    }

    [Fact]
    public async Task A_booking_without_an_address_fails_with_that_reason_and_the_others_are_still_sent()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var none = await QueueAsync(shop, await shop.AddAsync(tweak: b => b.GuestEmail = null));
        var blank = await QueueAsync(shop, await shop.AddAsync(tweak: b => b.GuestEmail = "  "));
        var good = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender();

        var sent = await Processor(shop, sender).RunOnceAsync(Token);

        Assert.Equal(1, sent);
        foreach (var id in new[] { none, blank })
        {
            var row = await RowAsync(shop, id);
            Assert.Equal((EmailStatus.Failed, EmailOutboxProcessor.NoAddress), (row.Status, row.LastError));
        }

        Assert.Equal(EmailStatus.Sent, (await RowAsync(shop, good)).Status);
    }

    [Theory]
    [InlineData("guest@example.test\r\nBcc: evil@example.test")]
    [InlineData("guest@example.test, evil@example.test")]
    [InlineData("Evil <evil@example.test>")]
    [InlineData("not an address")]
    public async Task An_address_that_could_add_a_header_or_a_recipient_is_refused_and_nothing_is_sent(string address)
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync(tweak: b => b.GuestEmail = address));
        var sender = new CapturingEmailSender();

        await Processor(shop, sender).RunOnceAsync(Token);

        var row = await RowAsync(shop, id);
        Assert.Equal((EmailStatus.Failed, EmailOutboxProcessor.BadAddress), (row.Status, row.LastError));
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public async Task One_message_that_breaks_does_not_stop_the_others_and_is_left_for_outcome_unknown()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var broken = await QueueAsync(shop, await shop.AddAsync(tweak: b => b.GuestEmail = "broken@example.test"));
        var fine = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender
        {
            Behaviour = m => m.To == "broken@example.test" ? throw new InvalidOperationException("boom guest@secret.test") : Task.CompletedTask,
        };
        var processor = Processor(shop, sender);

        var sent = await processor.RunOnceAsync(Token);

        Assert.Equal(1, sent);
        Assert.Equal(EmailStatus.Sent, (await RowAsync(shop, fine)).Status);
        Assert.Equal(EmailStatus.Sending, (await RowAsync(shop, broken)).Status);
        shop.Clock.Set(BookingShop.Now.AddMinutes(5));
        await processor.RunOnceAsync(Token);
        Assert.Equal(EmailStatus.Failed, (await RowAsync(shop, broken)).Status);
    }

    [Fact]
    public async Task A_stop_between_messages_leaves_the_rest_pending_and_the_message_in_flight_is_finished()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var ids = new List<int>();
        for (var i = 0; i < 3; i++)
            ids.Add(await QueueAsync(shop, await shop.AddAsync()));
        using var stop = new CancellationTokenSource();
        var sender = new CapturingEmailSender { Behaviour = _ => { stop.Cancel(); return Task.Delay(50, Token); } };

        var sent = await Processor(shop, sender).RunOnceAsync(stop.Token);

        Assert.Equal(1, sent);
        var states = new List<EmailStatus>();
        foreach (var id in ids) states.Add((await RowAsync(shop, id)).Status);
        Assert.Equal([EmailStatus.Sent, EmailStatus.Pending, EmailStatus.Pending], states);
    }

    [Fact]
    public async Task The_worker_sends_at_once_logs_no_address_and_stops_cleanly()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        var id = await QueueAsync(shop, await shop.AddAsync());
        var sender = new CapturingEmailSender();
        var logs = new CapturingLogs();
        var services = new ServiceCollection()
            .AddSingleton<IEmailSender>(sender).AddSingleton<TimeProvider>(shop.Clock)
            .AddSingleton(shop.Database.Factory())
            .AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(logs).AddLogging()
            .AddScoped<EmailOutboxProcessor>().BuildServiceProvider();
        var worker = new EmailWorker(services.GetRequiredService<IServiceScopeFactory>(), shop.Clock, NullLogger<EmailWorker>.Instance);

        await worker.StartAsync(Token);
        for (var i = 0; i < 100 && (await RowAsync(shop, id)).Status != EmailStatus.Sent; i++)
            await Task.Delay(100, Token);
        var stopping = worker.StopAsync(Token);
        await stopping.WaitAsync(TimeSpan.FromSeconds(5), Token);

        Assert.Equal(EmailStatus.Sent, (await RowAsync(shop, id)).Status);
        Assert.DoesNotContain("example.test", logs.Text);
        Assert.Contains("was sent", logs.Text);
    }

    [Fact]
    public async Task Hostile_names_reach_the_wire_encoded_and_cannot_add_a_header_through_the_real_sender()
    {
        await using var shop = await LifecycleShop.OpenAsync();
        await using (var db = shop.Database.Context())
        {
            await db.Hotels.ExecuteUpdateAsync(s => s.SetProperty(h => h.Name, "Grand\r\nBcc: evil@example.test"), Token);
            await db.HotelRooms.ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "<script>alert(1)</script>"), Token);
        }

        var id = await QueueAsync(shop, await shop.AddAsync(tweak: b => b.GuestName = "Mallory\r\nBcc: evil@example.test <b>x</b>"));
        await using var server = new FakeSmtpServer();
        var smtp = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            Host = "127.0.0.1", Port = server.Port, Security = EmailSecurity.None, FromAddress = "no-reply@example.test",
        }), NullLogger<SmtpEmailSender>.Instance, TimeSpan.FromSeconds(10));

        await Processor(shop, smtp).RunOnceAsync(Token);

        Assert.Equal(EmailStatus.Sent, (await RowAsync(shop, id)).Status);
        var lines = server.Received.ToString().Split("\r\n", StringSplitOptions.None).SelectMany(l => l.Split('\n')).ToList();
        Assert.DoesNotContain(lines, l => l.StartsWith("Bcc:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("&lt;script&gt;", server.Received.ToString());
        Assert.Contains(lines, l => l.StartsWith("Subject:", StringComparison.Ordinal));
    }
}

/// <summary>Collects everything logged, to look for what must never be there.</summary>
internal sealed class CapturingLogs : Microsoft.Extensions.Logging.ILoggerProvider
{
    private readonly System.Text.StringBuilder _text = new();

    public string Text
    {
        get
        {
            lock (_text) return _text.ToString();
        }
    }

    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Writer(this);

    public void Dispose()
    {
    }

    private sealed class Writer(CapturingLogs owner) : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (owner._text) owner._text.AppendLine(formatter(state, exception) + exception);
        }
    }
}
