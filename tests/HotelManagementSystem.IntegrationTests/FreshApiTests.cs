using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Web;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>AC-M7-01, AC-M2-10, AC-M2-11: the API on a database that setup has just created.</summary>
public sealed class FreshApiTests(FreshApi fresh) : IClassFixture<FreshApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task M7_01_an_empty_hotel_lists_no_rooms_and_is_healthy()
    {
        using var client = fresh.Api.CreateHttpsClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Token)).StatusCode);
        var rooms = await (await client.GetAsync("/api/hotelrooms", Token)).JsonAsync();
        Assert.Equal(0, rooms.GetArrayLength());
    }

    [Fact]
    public async Task M7_01_sign_up_confirm_sign_in_change_and_reset_password()
    {
        using var client = fresh.Api.CreateHttpsClient();
        var email = $"new-{Guid.NewGuid():N}@example.test";
        var signup = new
        {
            name = "New Guest", email, password = "First!Pass1", confirmPassword = "First!Pass1", userRole = "User",
        };
        await WaitForRolesAsync();

        var created = await (await client.PostAsJsonAsync("/api/account/signup", signup, Token)).JsonAsync();
        Responses.AssertCamelCase(created);
        Assert.Equal("User created successfully", created.GetProperty("successMessage").GetString());

        var duplicate = await (await client.PostAsJsonAsync("/api/account/signup", signup, Token))
            .JsonAsync(HttpStatusCode.BadRequest);
        Assert.Contains("already taken", duplicate.GetProperty("errorMessage").GetString());

        // The link of the confirmation mail points at the guest site.
        var link = MailedLink(email, "/confirm-email");
        await (await client.PostAsJsonAsync("/api/account/confirmemail",
            new { userId = link["userId"], code = link["code"] }, Token)).JsonAsync();

        using var signedIn = await fresh.Api.SignedInClientAsync(email, "First!Pass1");
        await (await signedIn.PostAsJsonAsync("/api/account/changepassword", new
        {
            oldPassword = "First!Pass1", newPassword = "Second!Pass1", confirmNewPassword = "Second!Pass1",
        }, Token)).JsonAsync();
        (await fresh.Api.SignedInClientAsync(email, "Second!Pass1")).Dispose();

        await (await client.PostAsJsonAsync("/api/account/sendresetpasswordlink", new { email }, Token)).JsonAsync();
        var reset = MailedLink(email, "/ResetPassword");
        await (await client.PostAsJsonAsync("/api/account/resetpassword", new
        {
            userId = reset["userid"], token = reset["token"], newPassword = "Third!Pass1",
            confirmNewPassword = "Third!Pass1",
        }, Token)).JsonAsync();
        (await fresh.Api.SignedInClientAsync(email, "Third!Pass1")).Dispose();
    }

    [Theory]
    [InlineData("GET", "/api/hotelrooms/1")]
    [InlineData("POST", "/api/hotelrooms/mark_as_booked")]
    [InlineData("POST", "/api/roomorder")]
    [InlineData("POST", "/api/roomorder/mark_payment_successful")]
    [InlineData("POST", "/api/stripepayment")]
    [InlineData("POST", "/api/account/changepassword")]
    public async Task M2_10_a_protected_endpoint_refuses_no_token_and_a_forged_token_as_a_problem(string method,
        string path)
    {
        // Signed with a key the API does not hold.
        const string forged = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9."
            + "eyJJZCI6IjEiLCJpc3MiOiJ0ZXN0LWlzc3VlciIsImF1ZCI6InRlc3QtYXVkaWVuY2UiLCJleHAiOjQxMDI0NDQ4MDB9."
            + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        using var client = fresh.Api.CreateHttpsClient();

        foreach (var token in new[] { null, forged })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path)
            {
                Content = method == "POST" ? JsonContent.Create(new { id = 1 }) : null,
            };
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await client.SendAsync(request, Token);

            var problem = await response.ProblemAsync(HttpStatusCode.Unauthorized, "unauthenticated");
            Responses.AssertNoInternals(problem.GetRawText());
        }
    }

    [Fact]
    public async Task M2_10_invalid_input_is_a_validation_problem_with_camelCase_field_names()
    {
        using var client = fresh.Api.CreateHttpsClient();

        var response = await client.PostAsJsonAsync("/api/account/signin", new { }, Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Responses.AssertNoInternals(problem.GetRawText());
        // Architecture 5.1: errors is "camelCase field -> messages".
        Assert.Equal(["password", "userName"],
            problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order());
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "userName": 12, "password": [] }""")]
    public async Task M2_10_an_unreadable_body_is_a_problem_without_internals(string body)
    {
        using var client = fresh.Api.CreateHttpsClient();

        var response = await client.PostAsync("/api/account/signin",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Token);

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Responses.AssertNoInternals(problem.GetRawText());
    }

    [Fact]
    public async Task M2_10_an_unknown_route_is_a_problem_with_a_reference()
    {
        using var client = fresh.Api.CreateHttpsClient();

        var response = await client.GetAsync("/api/nothing-here", Token);

        await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
    }

    [Theory]
    [InlineData(ApiFactory.Origin)]
    [InlineData(ApiFactory.SecondOrigin)]
    public async Task M2_11_a_configured_origin_may_call_and_read_the_reference(string origin)
    {
        using var client = fresh.Api.CreateHttpsClient();

        var preflight = await PreflightAsync(client, origin);
        Assert.Equal(origin, Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("authorization",
            string.Join(',', preflight.Headers.GetValues("Access-Control-Allow-Headers")),
            StringComparison.OrdinalIgnoreCase);

        var response = await GetFromAsync(client, origin);
        Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("X-Reference-Id",
            string.Join(',', response.Headers.GetValues("Access-Control-Expose-Headers")));
    }

    [Theory]
    [InlineData("http://evil.example.test")]
    [InlineData("http://guest.example.test:5104")]
    [InlineData("https://guest.example.test:5103")]
    [InlineData("http://guest.example.test.evil.test:5103")]
    [InlineData("http://second.example.test")]
    [InlineData("null")]
    public async Task M2_11_any_other_origin_is_refused(string origin)
    {
        using var client = fresh.Api.CreateHttpsClient();

        var preflight = await PreflightAsync(client, origin);
        var response = await GetFromAsync(client, origin);

        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static async Task<HttpResponseMessage> PreflightAsync(HttpClient client, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/roomorder");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return await client.SendAsync(request, Token);
    }

    private static async Task<HttpResponseMessage> GetFromAsync(HttpClient client, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/hotelrooms");
        request.Headers.Add("Origin", origin);
        return await client.SendAsync(request, Token);
    }

    private System.Collections.Specialized.NameValueCollection MailedLink(string email, string path)
    {
        var mail = fresh.Api.Mail.Sent.Last(m => m.To == email);
        var link = new Uri(Regex.Match(mail.HtmlBody, "href='([^']+)'").Groups[1].Value);
        Assert.Equal(ApiFactory.Origin + path, link.GetLeftPart(UriPartial.Path));
        return HttpUtility.ParseQueryString(link.Query);
    }

    /// <summary>The roles are created in the background after start.</summary>
    private async Task WaitForRolesAsync()
    {
        using var client = fresh.Api.CreateHttpsClient();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (await Database.ScalarAsync<int>(fresh.ConnectionString, "SELECT COUNT(*) FROM [Role]") < 3)
            await Task.Delay(100, limit.Token);
    }
}
