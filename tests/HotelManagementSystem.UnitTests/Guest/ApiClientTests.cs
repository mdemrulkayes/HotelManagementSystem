using System.Net;
using HotelManagementSystem.BlazorWasm.Helpers;
using HotelManagementSystem.BlazorWasm.Service;

namespace HotelManagementSystem.UnitTests.Guest;

public class ApiClientTests
{
    private readonly FakeApi _api = new();

    private ApiClient Client() => new(new HttpClient(_api) { BaseAddress = new Uri("http://api.test/api/") });

    private Task<ApiException> FailureAsync() =>
        Assert.ThrowsAsync<ApiException>(() => Client().GetAsync<List<string>>("things"));

    [Fact]
    public async Task ServerFailure_ShowsDesignTextAndReference_NotServerText()
    {
        _api.On("GET /api/things", HttpStatusCode.InternalServerError,
            new { detail = "System.NullReferenceException at X", errorMessage = "stack", referenceId = "ref-1" });

        var failure = await FailureAsync();

        Assert.Equal(ApiClient.ServerErrorText, failure.Message);
        Assert.Equal("ref-1", failure.ReferenceId);
    }

    [Fact]
    public async Task HtmlErrorPage_DoesNotReachTheUser()
    {
        _api.On("GET /api/things", HttpStatusCode.BadGateway, "<html>nginx</html>");

        Assert.Equal(ApiClient.ServerErrorText, (await FailureAsync()).Message);
    }

    [Fact]
    public async Task Unavailable_KeepsTheApiText()
    {
        _api.On("GET /api/things", HttpStatusCode.ServiceUnavailable,
            new { detail = "Payment is not available right now.", errorMessage = "Payment is not available right now. Reference: ref-2", referenceId = "ref-2" });

        var failure = await FailureAsync();

        Assert.Equal("Payment is not available right now.", failure.Message);
        Assert.Equal("ref-2", failure.ReferenceId);
    }

    [Fact]
    public async Task Refusal_ShowsErrorMessage_OrFieldErrors()
    {
        _api.On("GET /api/things", HttpStatusCode.BadRequest, new { errorMessage = "Username and password does not match" });
        Assert.Equal("Username and password does not match", (await FailureAsync()).Message);

        _api.On("GET /api/things", HttpStatusCode.BadRequest,
            new { errors = new { Email = new[] { "Invalid email." }, Name = new[] { "Name is required." } } });
        Assert.Equal("Invalid email.\nName is required.", (await FailureAsync()).Message);
    }

    [Fact]
    public async Task NetworkFailure_AndUnreadableBody_ShowUnreachableText()
    {
        _api.Fail("GET /api/things");
        Assert.Equal(ApiClient.UnreachableText, (await FailureAsync()).Message);

        _api.On("GET /api/things", HttpStatusCode.OK, "<html>not json</html>");
        Assert.Equal(ApiClient.UnreachableText, (await FailureAsync()).Message);
    }

    [Fact]
    public async Task MissingBaseAddress_FailsWithoutAnyRequest()
    {
        var failure = await Assert.ThrowsAsync<ApiException>(
            () => new ApiClient(new HttpClient(_api)).GetAsync<string>("things"));

        Assert.Equal(ApiClient.UnreachableText, failure.Message);
        Assert.Empty(_api.Calls);
    }

    [Theory]
    [InlineData("http://localhost:5101/api/", "http://localhost:5101/api/")]
    [InlineData("http://localhost:5101/api", "http://localhost:5101/api/")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("/api/", null)]
    [InlineData("ftp://host/api/", null)]
    public void ApiAddress_ComesFromConfigurationOrIsAbsent(string? configured, string? expected) =>
        Assert.Equal(expected, ApiSettings.FromConfiguration(configured).BaseAddress?.AbsoluteUri);

    [Theory]
    [InlineData("/rooms/2?checkIn=2027-01-20&checkOut=2027-01-23&guests=2", "/rooms/2?checkIn=2027-01-20&checkOut=2027-01-23&guests=2")]
    [InlineData("/booking/7?cancelled=true", "/booking/7?cancelled=true")]
    [InlineData("/https://evil.example/x", "/https://evil.example/x")]
    [InlineData("/javascript:alert(1)", "/javascript:alert(1)")]
    [InlineData(null, "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    [InlineData("rooms", "/")]
    public void ReturnUrl_StaysOnThisSite(string? given, string expected)
    {
        var local = ReturnUrl.Local(given);

        Assert.Equal(expected, local);
        Assert.Equal("hotel.example", new Uri(new Uri("https://hotel.example/"), local).Host);
    }
}
