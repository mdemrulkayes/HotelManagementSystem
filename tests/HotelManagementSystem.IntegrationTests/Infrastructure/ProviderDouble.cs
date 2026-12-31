using Business.Payments;
using HotelManagementSystem.UnitTests.Business;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// The fake gateway as the real host sees it: a paid session has a payment intent with the money received, and
/// <see cref="Pay"/> is the guest paying.
/// </summary>
internal sealed class ProviderDouble : IPaymentGateway
{
    public FakePaymentGateway Inner { get; } = new();

    /// <summary>Pays the session of a booking and gives its id.</summary>
    public string Pay(int bookingId)
    {
        var session = Inner.Sessions.Single(s => s.Request.BookingId == bookingId);
        session.State = SessionState.Complete;
        session.Paid = true;
        Inner.AddPayment($"pi_{session.Id}", session.Request.AmountCents);
        return session.Id;
    }

    public async Task<SessionLookup> GetSessionAsync(string sessionId, CancellationToken ct)
    {
        var found = await Inner.GetSessionAsync(sessionId, ct);
        return found.Session is { Paid: true } paid
            ? SessionLookup.Found(paid with { PaymentIntentId = $"pi_{paid.Id}" })
            : found;
    }

    public Task<SessionCreation> CreateSessionAsync(CheckoutSessionRequest request, CancellationToken ct) =>
        Inner.CreateSessionAsync(request, ct);

    public Task<SessionExpiry> ExpireSessionAsync(string sessionId, CancellationToken ct) =>
        Inner.ExpireSessionAsync(sessionId, ct);

    public Task<RefundLookup> GetRefundAsync(string refundId, CancellationToken ct) => Inner.GetRefundAsync(refundId, ct);

    public Task<PaymentIntentLookup> GetPaymentAsync(string paymentIntentId, CancellationToken ct) =>
        Inner.GetPaymentAsync(paymentIntentId, ct);

    public Task<RefundList> ListRefundsAsync(string paymentIntentId, CancellationToken ct) =>
        Inner.ListRefundsAsync(paymentIntentId, ct);

    public Task<RefundCreation> CreateRefundAsync(RefundRequest request, CancellationToken ct) =>
        Inner.CreateRefundAsync(request, ct);
}
