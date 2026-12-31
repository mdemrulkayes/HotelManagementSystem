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
}
