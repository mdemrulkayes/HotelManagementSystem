using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Business.Shared;
using Common.Contracts.Bookings;
using Common.Contracts.Shared;
using HotelManagementSystem.Api.Infrastructure.Errors;
using HotelManagementSystem.UnitTests.Platform;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class ApiContractTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ErrorCodes.ValidationFailed, 400)]
    [InlineData(ErrorCodes.InvalidSignature, 400)]
    [InlineData(ErrorCodes.Unauthenticated, 401)]
    [InlineData(ErrorCodes.Forbidden, 403)]
    [InlineData(ErrorCodes.AccountNotLinked, 403)]
    [InlineData(ErrorCodes.NotFound, 404)]
    [InlineData(ErrorCodes.RoomUnavailable, 409)]
    [InlineData(ErrorCodes.OwnHoldExists, 409)]
    [InlineData(ErrorCodes.StatusChanged, 409)]
    [InlineData(ErrorCodes.NotAllowed, 409)]
    [InlineData(ErrorCodes.AlreadyReviewed, 409)]
    [InlineData(ErrorCodes.PaymentUnavailable, 503)]
    [InlineData(ErrorCodes.ServerError, 500)]
    public void Each_error_code_has_the_status_of_the_contract(string code, int status) =>
        Assert.Equal(status, GlobalExceptionHandler.StatusFor(code));

    [Fact]
    public void An_application_failure_needs_a_code() =>
        Assert.Throws<ArgumentException>(() => new AppException(" ", "text"));

    [Fact]
    public async Task Checkout_without_a_payment_key_is_unavailable_and_says_nothing_technical()
    {
        await using var host = TestSignIn.Host(overrides: ("Stripe:ApiKey", ""));
        using var client = TestSignIn.Client(host, "guest-1");

        var response = await client.PostAsJsonAsync("/api/stripepayment",
            new StripePaymentDTO { ProductName = "Room", Amount = 10 }, Token);
        var body = await response.Content.ReadAsStringAsync(Token);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(ErrorCodes.PaymentUnavailable, json.RootElement.GetProperty("code").GetString());
        Assert.Contains(json.RootElement.GetProperty("referenceId").GetString()!,
            json.RootElement.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain("Stripe", body);
        Assert.DoesNotContain("Exception", body);
    }

    [Theory]
    [InlineData("", 10)]
    [InlineData("Room", 0)]
    [InlineData("Room", -5)]
    [InlineData("Room", 1_000_000)]
    public async Task Checkout_refuses_a_bad_request(string name, long amount)
    {
        await using var host = TestSignIn.Host();
        using var client = TestSignIn.Client(host, "guest-1");

        var response = await client.PostAsJsonAsync("/api/stripepayment",
            new StripePaymentDTO { ProductName = name, Amount = amount }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
