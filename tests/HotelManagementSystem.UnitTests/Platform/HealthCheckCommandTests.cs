using System.Net;
using HotelManagementSystem.Hosting;

namespace HotelManagementSystem.UnitTests.Platform;

public sealed class HealthCheckCommandTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null, 8080)]
    [InlineData("http://+:5101", null, 5101)]
    [InlineData("https://localhost:7001;http://0.0.0.0:5102", null, 5102)]
    [InlineData(null, "9000;9001", 9000)]
    [InlineData("https://localhost:7001", "8085", 8085)]
    public void Uses_the_plain_http_port_of_the_app(string? urls, string? ports, int expected)
    {
        Assert.Equal($"http://localhost:{expected}/health/ready",
            HealthCheckCommand.ReadyAddress(urls, ports).ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, 0)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 1)]
    public async Task Maps_the_answer_to_an_exit_code(HttpStatusCode status, int exitCode)
    {
        using var client = new HttpClient(new Stub(_ => new HttpResponseMessage(status)));

        Assert.Equal(exitCode,
            await HealthCheckCommand.ProbeAsync(client, new Uri("http://localhost/health/ready"), Token));
    }

    [Fact]
    public async Task No_connection_and_cancellation_are_unhealthy()
    {
        using var refused = new HttpClient(new Stub(_ => throw new HttpRequestException("refused")));
        var address = new Uri("http://localhost/health/ready");

        Assert.Equal(1, await HealthCheckCommand.ProbeAsync(refused, address, Token));
        Assert.Equal(1, await HealthCheckCommand.ProbeAsync(refused, address, new CancellationToken(true)));
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}
