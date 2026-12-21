using System.Net;
using System.Security.Cryptography;
using System.Text;
using Hadar.Core;

namespace Hadar.Tests;

public class UpdateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hadar-update-" + Guid.NewGuid().ToString("N"));
    public UpdateTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Fake(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(answer(request.RequestUri!));
    }
    private static HttpResponseMessage Text(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static string Feed(string version, string hash, string host = "github.com") =>
        $$"""{ "latest_version": "{{version}}", "download_url": "{{(host == "github.com" ? $"https://github.com/talmidhon/Hadar/releases/download/v{version}/Hadar.exe" : $"https://gitlab.com/talmidhon/Hadar/-/raw/bin-{version}/Hadar.exe")}}", "sha256": "{{hash}}", "whats_new": "x" }""";
    private static readonly Uri GitHubFeed = new(Distribution.UpdateFeed);
    private static readonly string Zeros = new('0', 64);

    [Fact]
    public async Task Same_or_older_version_is_not_offered()
    {
        var updates = new AppUpdates(new HttpClient(new Fake(_ => Text(Feed("0.1.0", Zeros)))), GitHubFeed);
        Assert.Null(await updates.CheckAsync(new Version(0, 1, 0), default));
        Assert.Null(await updates.CheckAsync(new Version(0, 2, 0), default));
    }

    [Fact]
    public async Task Fourth_number_counts_as_newer()
    {
        var updates = new AppUpdates(new HttpClient(new Fake(_ => Text(Feed("1.0.1.2", Zeros)))), GitHubFeed);
        Assert.NotNull(await updates.CheckAsync(new Version(1, 0, 1), default));
        Assert.Null(await updates.CheckAsync(new Version(1, 0, 1, 2), default));
    }

    [Fact]
    public async Task Newer_version_is_offered_with_its_text()
    {
        var updates = new AppUpdates(new HttpClient(new Fake(_ => Text(Feed("0.2.0", Zeros)))), GitHubFeed);
        var release = await updates.CheckAsync(new Version(0, 1, 0), default);
        Assert.Equal("0.2.0", release!.Version);
        Assert.Equal("x", release.For(new Version(0, 1, 0)).WhatsNew);
    }

    [Theory]
    [InlineData("https://evil.example/Hadar.exe")]
    [InlineData("https://github.com/someone-else/Hadar/releases/download/v0.2.0/Hadar.exe")]
    [InlineData("http://github.com/talmidhon/Hadar/releases/download/v0.2.0/Hadar.exe")]
    [InlineData("https://github.com/talmidhon/Hadar/releases/download/v0.2.0/Other.exe?x=1")]
    public async Task Download_link_outside_the_repository_is_rejected(string link)
    {
        var json = $$"""{ "latest_version": "0.2.0", "download_url": "{{link}}", "sha256": "{{Zeros}}" }""";
        var updates = new AppUpdates(new HttpClient(new Fake(_ => Text(json))), GitHubFeed);
        await Assert.ThrowsAsync<InvalidDataException>(() => updates.CheckAsync(new Version(0, 1, 0), default));
    }

    [Fact]
    public async Task Feed_from_another_owner_is_rejected()
    {
        var updates = new AppUpdates(new HttpClient(new Fake(_ => Text(Feed("0.2.0", Zeros)))), new Uri("https://raw.githubusercontent.com/someone/Hadar/main/version.json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => updates.CheckAsync(new Version(0, 1, 0), default));
    }

    [Fact]
    public async Task Wrong_hash_stops_the_update_and_deletes_the_download()
    {
        var bytes = Encoding.UTF8.GetBytes("not the real program");
        var http = new HttpClient(new Fake(u => u.Host == "github.com" ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) } : Text(Feed("0.2.0", Zeros))));
        var updates = new AppUpdates(http, GitHubFeed);
        var release = (await updates.CheckAsync(new Version(0, 1, 0), default))!;
        await Assert.ThrowsAsync<InvalidDataException>(() => updates.StageAsync(release, _dir, new Progress<TransferProgress>(), default));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Correct_hash_keeps_the_download()
    {
        var bytes = Encoding.UTF8.GetBytes("the real program");
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var http = new HttpClient(new Fake(u => u.Host == "github.com" ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) } : Text(Feed("0.2.0", hash))));
        var updates = new AppUpdates(http, GitHubFeed);
        var release = (await updates.CheckAsync(new Version(0, 1, 0), default))!;
        var path = await updates.StageAsync(release, _dir, new Progress<TransferProgress>(), default);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Unavailable_github_falls_back_to_gitlab()
    {
        var http = new HttpClient(new Fake(u => u.Host == "raw.githubusercontent.com" ? new(HttpStatusCode.NotFound) : Text(Feed("0.2.0", Zeros, "gitlab.com"))));
        var service = new UpdateService(http, null, new Version(0, 1, 0));
        var release = await service.CheckAsync(default);
        Assert.Equal("0.2.0", release!.Version);
    }

    [Fact]
    public async Task Both_sources_down_leaves_no_update_and_no_error()
    {
        var service = new UpdateService(new HttpClient(new Fake(_ => new(HttpStatusCode.NotFound))), null, new Version(0, 1, 0));
        Assert.Null(await service.CheckAsync(default));
    }

    [Fact]
    public void Version_files_in_the_repository_are_valid()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "version.json"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        foreach (var name in new[] { "version.json", "version.gitlab.json" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(root!, name));
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, name + " must have no BOM");
            var feed = System.Text.Json.JsonSerializer.Deserialize(bytes, UpdateJson.Default.AppRelease)!;
            new AppUpdates(new HttpClient(), new Uri(name == "version.json" ? Distribution.UpdateFeed : Distribution.BackupFeed)).Validate(feed);
        }
    }
}
