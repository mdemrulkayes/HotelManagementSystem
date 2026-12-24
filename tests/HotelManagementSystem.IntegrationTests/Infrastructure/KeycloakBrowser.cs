using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HotelManagementSystem.IntegrationTests.Infrastructure;

/// <summary>The tokens of one sign-in at the guest client.</summary>
internal sealed record Tokens(string Access, string Id, string Refresh);

/// <summary>
/// A person at a browser, without the browser: follows redirects by hand, fills in the forms of Keycloak's pages and
/// ends with the authorization code of the guest client, which it exchanges for tokens (code flow with PKCE). Each
/// instance has its own cookies, so it is one browser.
/// </summary>
internal sealed partial class KeycloakBrowser : IDisposable
{
    public const string RedirectUri = "http://localhost:5103/authentication/login-callback";
    public const string ClientId = "hms-guest";

    private readonly KeycloakFixture _keycloak;
    private readonly HttpClient _http;

    public KeycloakBrowser(KeycloakFixture keycloak)
    {
        _keycloak = keycloak;
        _http = new HttpClient(new LooseCookies(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }),
            disposeHandler: true);
    }

    public void Dispose() => _http.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a person does on a page that asks for something, by the fields it has.</summary>
    internal sealed record Step(string Realm, string Page, Dictionary<string, string> Fields);

    /// <summary>
    /// Signs in and returns the page the flow stopped at: a code (Success) or a page the callback could not pass.
    /// <paramref name="onPage"/> answers every form: it returns the values to send, or null to stop here.
    /// </summary>
    public async Task<Outcome> AuthorizeAsync(string realm, Func<Step, Dictionary<string, string>?> onPage,
        string? idpHint = null, string? loginHint = null, bool registration = false)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["redirect_uri"] = RedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid profile email",
            ["state"] = Guid.NewGuid().ToString("N"),
            ["nonce"] = Guid.NewGuid().ToString("N"),
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        };
        if (idpHint is not null)
            query["kc_idp_hint"] = idpHint;
        if (loginHint is not null)
            query["login_hint"] = loginHint;

        var url = new Uri($"{_keycloak.Authority(realm)}/protocol/openid-connect/{(registration ? "registrations" : "auth")}?"
            + string.Join('&', query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")));
        return await ContinueAsync(url, verifier, onPage, realm);
    }

    /// <summary>Opens an address in this browser (for example a link of a mail) and goes on with the pages.</summary>
    public async Task<Outcome> ContinueAsync(Uri address, string verifier, Func<Step, Dictionary<string, string>?> onPage,
        string realm = KeycloakFixture.Realm)
    {
        HttpResponseMessage response = await _http.GetAsync(address, Token);
        var trail = new List<string>();
        for (var step = 0; step < 15; step++)
        {
            // Responses are small and buffered; the browser is disposed after the test.
            {
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    var location = new Uri(response.RequestMessage!.RequestUri!, response.Headers.Location!);
                    trail.Add($"redirect to {location.GetLeftPart(UriPartial.Path)}");
                    if (location.AbsoluteUri.StartsWith(RedirectUri, StringComparison.Ordinal))
                    {
                        var parameters = System.Web.HttpUtility.ParseQueryString(location.Query);
                        return parameters["code"] is { } code
                            ? new Outcome(code, verifier, null, trail)
                            : new Outcome(null, verifier, $"error={parameters["error"]} {parameters["error_description"]}", trail);
                    }

                    response = await _http.GetAsync(location, Token);
                    continue;
                }

                var html = await response.Content.ReadAsStringAsync(Token);
                var form = Form.Find(html, response.RequestMessage!.RequestUri!);
                trail.Add($"page {Describe(html)}");
                if (form is null)
                    return new Outcome(null, verifier, "no form on " + Describe(html), trail);

                var realmOfPage = RealmPattern().Match(form.Action.AbsolutePath) is { Success: true } m
                    ? m.Groups[1].Value : realm;
                var answers = onPage(new Step(realmOfPage, Describe(html), form.Fields));
                if (answers is null)
                    return new Outcome(null, verifier, "stopped at " + Describe(html), trail);

                var send = new Dictionary<string, string>(form.Fields);
                foreach (var (key, value) in answers)
                    send[key] = value;
                response = await _http.PostAsync(form.Action, new FormUrlEncodedContent(send), Token);
            }
        }

        return new Outcome(null, verifier, "too many steps", trail);
    }

    /// <summary>Signs in with a name and password of a realm, going through the pages Keycloak shows.</summary>
    public async Task<Tokens> SignInAsync(string realm, string username, string password, string? idpHint = null,
        Func<Step, Dictionary<string, string>?>? extra = null)
    {
        var outcome = await AuthorizeAsync(realm, step =>
        {
            if (extra?.Invoke(step) is { } special)
                return special;
            return Credentials(step, username, password);
        }, idpHint);
        Assert.True(outcome.Code is not null, "Sign-in did not return a code: " + outcome.Describe());
        return await ExchangeAsync(realm, outcome);
    }

    /// <summary>Answers a login page (the password, and the name when it asks) and refuses anything else.</summary>
    public static Dictionary<string, string>? Credentials(Step step, string username, string password) =>
        step.Fields.ContainsKey("password")
            ? new Dictionary<string, string> { ["username"] = username, ["password"] = password }
            : null;

    public async Task<Tokens> ExchangeAsync(string realm, Outcome outcome)
    {
        using var response = await _http.PostAsync($"{_keycloak.Authority(realm)}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = ClientId, ["code"] = outcome.Code!,
                ["redirect_uri"] = RedirectUri, ["code_verifier"] = outcome.Verifier,
            }), Token);
        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.IsSuccessStatusCode, "Token request failed: " + body);
        var json = JsonNode.Parse(body)!;
        return new Tokens(json["access_token"]!.GetValue<string>(), json["id_token"]!.GetValue<string>(),
            json["refresh_token"]!.GetValue<string>());
    }

    /// <summary>The refresh grant, as the sites use it. Returns the status and the error name, if any.</summary>
    public async Task<(HttpStatusCode Status, string? Error, string? Access)> RefreshAsync(string realm, string refresh)
    {
        using var response = await _http.PostAsync($"{_keycloak.Authority(realm)}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = ClientId, ["refresh_token"] = refresh,
            }), Token);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!;
        return (response.StatusCode, json["error"]?.GetValue<string>(), json["access_token"]?.GetValue<string>());
    }

    internal sealed record Outcome(string? Code, string Verifier, string? Problem, List<string> Trail)
    {
        public string Describe() => $"{Problem}; steps: {string.Join(" > ", Trail)}";
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The title and the first message of a page, for failure messages and to tell pages apart.</summary>
    private static string Describe(string html)
    {
        var text = TagPattern().Replace(ScriptPattern().Replace(html, " "), " ");
        text = System.Net.WebUtility.HtmlDecode(Regex.Replace(text, @"\s+", " ")).Trim();
        return text.Length > 300 ? text[..300] : text;
    }

    [GeneratedRegex("/realms/([^/]+)/")]
    private static partial Regex RealmPattern();

    [GeneratedRegex("<script.*?</script>|<style.*?</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptPattern();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagPattern();

    /// <summary>The first form of a page that posts somewhere, with the fields it would send.</summary>
    private sealed partial record Form(Uri Action, Dictionary<string, string> Fields)
    {
        public static Form? Find(string html, Uri page)
        {
            foreach (Match form in FormPattern().Matches(html))
            {
                var attributes = Attributes(form.Groups[1].Value);
                if (!attributes.TryGetValue("action", out var action))
                    continue;

                var fields = new Dictionary<string, string>();
                foreach (Match input in InputPattern().Matches(form.Groups[2].Value))
                {
                    var a = Attributes(input.Value);
                    if (a.TryGetValue("name", out var name) && a.GetValueOrDefault("type") is not ("submit" or "button" or "radio" or "checkbox"))
                        fields[name] = WebUtility.HtmlDecode(a.GetValueOrDefault("value", ""));
                }

                // Buttons that choose an action, such as "Add to existing account".
                foreach (Match button in ButtonPattern().Matches(form.Groups[2].Value))
                {
                    var a = Attributes(button.Value);
                    if (a.TryGetValue("name", out var name) && a.TryGetValue("value", out var value))
                        fields.TryAdd(name, WebUtility.HtmlDecode(value));
                }

                return new Form(new Uri(page, WebUtility.HtmlDecode(action)), fields);
            }

            return null;
        }

        private static Dictionary<string, string> Attributes(string tag) =>
            AttributePattern().Matches(tag).ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => m.Groups[2].Value,
                StringComparer.Ordinal);

        [GeneratedRegex("<form([^>]*)>(.*?)</form>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex FormPattern();

        [GeneratedRegex("<input[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex InputPattern();

        [GeneratedRegex("<button[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex ButtonPattern();

        [GeneratedRegex("([\\w-]+)=\"([^\"]*)\"")]
        private static partial Regex AttributePattern();
    }
}
