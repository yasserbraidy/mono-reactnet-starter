using System.Net;
using Core.Test.Infrastructure;
using Xunit;

namespace Core.Test;

/// <summary>
/// The <c>Local</c> file storage provider serves what it wrote at <c>FileStorage:Local:BaseUrl</c> through its own
/// mapping (<c>Core.Api/Spa/LocalUploadsHosting.cs</c>): only flat <c>.webp</c> names directly inside
/// <c>BasePath</c>, never a listing, never another type or folder, and only while the provider is <c>Local</c>.
/// The real API runs against a throw-away base folder. The client static files still hide <c>wwwroot/uploads</c>
/// (see <see cref="ClientHostingTests"/>).
/// </summary>
[Collection("Integration")]
public sealed class LocalUploadsServingTests(PgContainerFixture pg) : IntegrationTestBase(pg)
{
    private const string ImageBody = "fake-webp-bytes";
    private const string OutsideSecret = "secret-outside-base-path";

    /// <summary>Starts the API with a base folder holding one image, one text file and one sub-folder file.</summary>
    private async Task<(ApiHost Api, IAsyncDisposable Cleanup)> StartAsync(string provider = "Local")
    {
        var root = Path.Combine(Path.GetTempPath(), "core-test-uploads-" + Guid.NewGuid().ToString("N"));
        var basePath = Path.Combine(root, "files");
        Directory.CreateDirectory(Path.Combine(basePath, "sub"));
        await File.WriteAllTextAsync(Path.Combine(basePath, "abc123.webp"), ImageBody);
        await File.WriteAllTextAsync(Path.Combine(basePath, "notes.txt"), OutsideSecret);
        await File.WriteAllTextAsync(Path.Combine(basePath, "sub", "inner.webp"), OutsideSecret);
        await File.WriteAllTextAsync(Path.Combine(root, "outside.webp"), OutsideSecret);

        var api = await ApiHost.StartAsync(
            pg.ConnectionString,
            ("FileStorage__Provider", provider),
            ("FileStorage__Local__BasePath", basePath),
            ("FileStorage__Local__BaseUrl", "/uploads/test-media"));

        return (api, new Cleanup(async () =>
        {
            await api.DisposeAsync();
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }));
    }

    /// <summary>A stored image is served back as image/webp, with nosniff and a cache header.</summary>
    [Fact]
    public async Task Stored_webp_is_served()
    {
        var (api, cleanup) = await StartAsync();
        await using var _ = cleanup;

        var response = await api.Client.GetAsync("/uploads/test-media/abc123.webp");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(ImageBody, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Other file types, sub-folders, traversal, the folder itself and a missing name are all not served.</summary>
    [Theory]
    [InlineData("/uploads/test-media/notes.txt")]
    [InlineData("/uploads/test-media/sub/inner.webp")]
    [InlineData("/uploads/test-media/../outside.webp")]
    [InlineData("/uploads/test-media/%2e%2e/outside.webp")]
    [InlineData("/uploads/test-media/..%2foutside.webp")]
    [InlineData("/uploads/test-media/")]
    [InlineData("/uploads/test-media")]
    [InlineData("/uploads/test-media/missing.webp")]
    public async Task Everything_but_a_flat_webp_is_not_reachable(string path)
    {
        var (api, cleanup) = await StartAsync();
        await using var _ = cleanup;

        var response = await api.Client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(OutsideSecret, body);
    }

    /// <summary>With the Cloudflare provider the local mapping is not added, so nothing is served from the folder.</summary>
    [Fact]
    public async Task Nothing_is_served_while_the_provider_is_not_local()
    {
        var (api, cleanup) = await StartAsync(provider: "Cloudflare");
        await using var _ = cleanup;

        var response = await api.Client.GetAsync("/uploads/test-media/abc123.webp");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class Cleanup(Func<ValueTask> dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => dispose();
    }
}
