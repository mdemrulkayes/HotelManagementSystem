using System.Net;
using System.Net.Sockets;
using System.Text;

namespace HotelManagementSystem.UnitTests.Platform;

/// <summary>Just enough SMTP on a loopback port for one connection.</summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;

    public FakeSmtpServer(bool rejectRecipient = false, bool silent = false)
    {
        _listener.Start();
        _serving = ServeAsync(rejectRecipient, silent);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public StringBuilder Received { get; } = new();

    private async Task ServeAsync(bool rejectRecipient, bool silent)
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            if (silent)
            {
                await Task.Delay(Timeout.Infinite, _stop.Token);
            }

            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 fake");

            var inData = false;
            while (await reader.ReadLineAsync(_stop.Token) is { } line)
            {
                if (inData)
                {
                    if (line == ".")
                    {
                        inData = false;
                        await writer.WriteLineAsync("250 queued");
                    }
                    else
                    {
                        Received.AppendLine(line);
                    }

                    continue;
                }

                var verb = line.Split(' ')[0].ToUpperInvariant();
                if (verb == "DATA")
                {
                    inData = true;
                    await writer.WriteLineAsync("354 go");
                }
                else if (verb == "RCPT" && rejectRecipient)
                {
                    await writer.WriteLineAsync("550 no such user " + line);
                }
                else if (verb == "QUIT")
                {
                    await writer.WriteLineAsync("221 bye");
                    return;
                }
                else
                {
                    await writer.WriteLineAsync("250 ok");
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _serving;
        _listener.Stop();
        _stop.Dispose();
    }
}
