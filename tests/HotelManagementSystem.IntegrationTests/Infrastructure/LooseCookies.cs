using System.Net.Http.Headers;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>
/// Cookies for a browser that talks plain http to a test container. Keycloak marks its cookies <c>Secure</c> even
/// then, and <see cref="System.Net.CookieContainer"/> would refuse to send them back. Matches by path as a browser
/// does and honours expiry; ignores <c>Secure</c> and <c>SameSite</c>.
/// </summary>
internal sealed class LooseCookies(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly List<(string Name, string Value, string Path)> _jar = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        string[] matching;
        lock (_jar)
            matching = _jar.Where(c => path.StartsWith(c.Path, StringComparison.Ordinal))
                .OrderByDescending(c => c.Path.Length).Select(c => $"{c.Name}={c.Value}").ToArray();
        if (matching.Length > 0)
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", matching));

        var response = await base.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            lock (_jar)
            {
                foreach (var cookie in cookies)
                    Store(cookie, path);
            }
        }

        return response;
    }

    private void Store(string header, string requestPath)
    {
        var parts = header.Split(';').Select(p => p.Trim()).ToArray();
        var pair = parts[0].Split('=', 2);
        if (pair.Length != 2)
            return;

        var cookiePath = parts.Skip(1).Select(p => p.Split('=', 2))
            .FirstOrDefault(p => p[0].Equals("Path", StringComparison.OrdinalIgnoreCase) && p.Length == 2)?[1]
            ?? requestPath;
        var expired = parts.Skip(1).Select(p => p.Split('=', 2)).Any(p =>
            (p[0].Equals("Max-Age", StringComparison.OrdinalIgnoreCase) && p.Length == 2 && int.TryParse(p[1], out var age) && age <= 0)
            || (p[0].Equals("Expires", StringComparison.OrdinalIgnoreCase) && p.Length == 2
                && DateTimeOffset.TryParse(p[1], out var until) && until < DateTimeOffset.UtcNow));

        _jar.RemoveAll(c => c.Name == pair[0] && c.Path == cookiePath);
        if (!expired && pair[1].Length > 0)
            _jar.Add((pair[0], pair[1], cookiePath));
    }
}
