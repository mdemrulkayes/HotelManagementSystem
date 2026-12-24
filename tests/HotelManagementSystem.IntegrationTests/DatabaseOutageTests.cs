using System.Net;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>AC-M2-10: a database that goes away under a running API. It has a database of its own.</summary>
public sealed class DatabaseOutageTests(FreshApi fresh) : IClassFixture<FreshApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task M2_10_the_app_stays_live_answers_generically_and_recovers()
    {
        using var client = fresh.Api.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/search-options", Token)).StatusCode);

        await Database.SetOnlineAsync(fresh.ConnectionString, false);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Token)).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,
                (await client.GetAsync("/health/ready", Token)).StatusCode);

            var response = await client.GetAsync("/api/search-options", Token);

            var problem = await response.ProblemAsync(HttpStatusCode.InternalServerError, "server_error");
            var body = problem.GetRawText();
            Responses.AssertNoInternals(body);
            Assert.DoesNotContain(Database.Name(fresh.ConnectionString), body);
            var reference = problem.GetProperty("referenceId").GetString()!;
            // The details are in the log, under that reference.
            Assert.Contains(fresh.Api.Log.Entries,
                e => e.Message.Contains(reference) && e.Exception is not null);
        }
        finally
        {
            await Database.SetOnlineAsync(fresh.ConnectionString, true);
        }

        // The connection pool keeps failing for a moment after the database is back, so wait for readiness.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(90));
        while ((await client.GetAsync("/health/ready", limit.Token)).StatusCode != HttpStatusCode.OK)
            await Task.Delay(500, limit.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/search-options", Token)).StatusCode);
    }
}
