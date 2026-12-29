using System.Net;
using System.Net.Http.Headers;
using HotelManagementSystem.IntegrationTests.Infrastructure;

namespace HotelManagementSystem.IntegrationTests;

/// <summary>AC-M5-14: E17 <c>GET /images/{fileName}</c> over HTTP, from a real folder, for anyone.</summary>
public sealed class ImageServingTests(CatalogueApi catalogue) : IClassFixture<CatalogueApi>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("a-first.png", "image/png")]
    [InlineData("b-second.jpg", "image/jpeg")]
    public async Task M5_14_an_image_is_served_to_anyone_with_safe_headers(string file, string type)
    {
        using var client = catalogue.Api.CreateHttpsClient();

        var response = await client.GetAsync("/images/" + file, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType?.ToString());
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        // The name is random, so the content never changes and may be kept for a year.
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
        Assert.Contains("default-src 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.False(response.Content.Headers.Contains("Content-Disposition"));
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(catalogue.ImagesRoot, file), Token),
            await response.Content.ReadAsByteArrayAsync(Token));
    }

    [Fact]
    public async Task M5_14_the_address_in_a_room_is_one_that_the_api_serves()
    {
        using var client = catalogue.Api.CreateHttpsClient();
        var search = await (await client.GetAsync("/api/rooms" + CatalogueApiTests.WithStay($"?hotelId={catalogue.HarbourHotel}"), Token)).JsonAsync();
        var address = search.GetProperty("rooms").GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("roomId").GetInt32() == catalogue.Gamma).GetProperty("imageUrl").GetString()!;

        // The public base address is the one a browser would use; here the test host answers on its own address.
        var response = await client.GetAsync(new Uri(address).AbsolutePath, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task M5_14_a_repeat_request_with_the_etag_is_not_modified()
    {
        using var client = catalogue.Api.CreateHttpsClient();
        var first = await client.GetAsync("/images/a-first.png", Token);
        using var again = new HttpRequestMessage(HttpMethod.Get, "/images/a-first.png");
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);

        var second = await client.SendAsync(again, Token);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Fact]
    public async Task M5_14_an_image_needs_no_token_and_a_wrong_token_changes_nothing()
    {
        using var client = catalogue.Api.ClientFor("not-a-token");

        var response = await client.GetAsync("/images/a-first.png", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task M5_14_only_get_and_head_are_answered()
    {
        using var client = catalogue.Api.CreateHttpsClient();

        var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/images/a-first.png"), Token);
        var post = await client.PostAsync("/images/a-first.png", new ByteArrayContent(CatalogueApi.Png), Token);
        var delete = await client.DeleteAsync("/images/a-first.png", Token);
        var put = await client.PutAsync("/images/new.png", new ByteArrayContent(CatalogueApi.Png), Token);

        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, put.StatusCode);
        Assert.True(File.Exists(Path.Combine(catalogue.ImagesRoot, "a-first.png")));
        Assert.False(File.Exists(Path.Combine(catalogue.ImagesRoot, "new.png")));
    }

    [Theory]
    [InlineData("missing.png")]
    [InlineData("A-FIRST.PNG.bak")]
    // Files that are in the folder but are not images of ours.
    [InlineData("note.txt")]
    [InlineData("page.html")]
    [InlineData("vector.svg")]
    // Anything with a further segment, however it is written.
    [InlineData("nested/inner.png")]
    [InlineData("nested%2finner.png")]
    [InlineData("../hms-outside-secret.txt")]
    [InlineData("..%2fhms-outside-secret.txt")]
    [InlineData("%2e%2e/hms-outside-secret.txt")]
    [InlineData("%2e%2e%2fhms-outside-secret.txt")]
    [InlineData("..%5chms-outside-secret.txt")]
    [InlineData("..%2fhms-outside-secret.png")]
    [InlineData("%2e%2e%2fhms-outside-secret.png")]
    [InlineData("..%5chms-outside-secret.png")]
    [InlineData("%2e%2e%5chms-outside-secret.png")]
    [InlineData("..\\hms-outside-secret.png")]
    [InlineData("nested/../a-first.png/..")]
    [InlineData("%252e%252e%252fhms-outside-secret.txt")]
    [InlineData("....//hms-outside-secret.txt")]
    [InlineData("a-first.png/")]
    [InlineData("a-first.png/extra")]
    [InlineData("")]
    [InlineData("nested")]
    [InlineData("nested/")]
    [InlineData(".")]
    public async Task M5_14_a_path_that_is_not_one_of_our_images_is_refused_and_leaks_nothing(string path)
    {
        using var client = catalogue.Api.CreateHttpsClient();

        // The raw request line is sent as typed: the client must not tidy the path first.
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("https://localhost/images/" + path, UriKind.Absolute));
        var response = await client.SendAsync(request, Token);

        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"/images/{path}: {(int)response.StatusCode}");
        Assert.DoesNotContain("outside-secret-value", body);
        Assert.DoesNotContain("alert(1)", body);
        Assert.DoesNotContain("text, not an image", body);
        Assert.DoesNotContain(catalogue.ImagesRoot, body);
        Assert.False(response.Content.Headers.ContentType?.MediaType?.StartsWith("image/") ?? false);
    }

    [Theory]
    [InlineData("nested%5cinner.png")]
    [InlineData("nested\\inner.png")]
    public async Task M5_14_a_backslash_never_reaches_into_a_subfolder(string path)
    {
        using var client = catalogue.Api.CreateHttpsClient();

        var response = await client.GetAsync("/images/" + path, Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task M5_14_the_folder_cannot_be_listed()
    {
        using var client = catalogue.Api.CreateHttpsClient();

        foreach (var path in new[] { "/images", "/images/", "/images?x=1", "/images/*", "/images/?" })
        {
            var response = await client.GetAsync(path, Token);
            var body = await response.Content.ReadAsStringAsync(Token);

            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("a-first.png", body);
        }
    }

    [Fact]
    public async Task M5_14_an_unknown_image_is_a_problem_with_a_reference()
    {
        using var client = catalogue.Api.CreateHttpsClient();

        var response = await client.GetAsync("/images/not-there.png", Token);

        await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task M5_14_a_file_added_after_start_is_served_without_a_restart()
    {
        using var client = catalogue.Api.CreateHttpsClient();
        var name = $"late-{Guid.NewGuid():N}.png";
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/images/" + name, Token)).StatusCode);
        await File.WriteAllBytesAsync(Path.Combine(catalogue.ImagesRoot, name), CatalogueApi.Png, Token);

        var response = await client.GetAsync("/images/" + name, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        File.Delete(Path.Combine(catalogue.ImagesRoot, name));
    }
}
