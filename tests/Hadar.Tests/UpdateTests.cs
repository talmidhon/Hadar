using System.Net;
using System.Text.RegularExpressions;
using Hadar.Core;

namespace Hadar.Tests;

/// <summary>How Hadar uses the shared kit. The kit's own rules are tested in the kit.</summary>
public class UpdateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hadar-update-" + Guid.NewGuid().ToString("N"));
    public UpdateTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private static string Repository()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "version.json"))) root = Path.GetDirectoryName(root);
        return root!;
    }

    [Fact]
    public void Addresses_installed_copies_depend_on_do_not_change()
    {
        Assert.Equal("https://raw.githubusercontent.com/talmidhon/Hadar/main/version.json", AppIdentity.App.GitHubFeed);
        Assert.Equal("https://gitlab.com/talmidhon/Hadar/-/raw/main/version.gitlab.json", AppIdentity.App.GitLabFeed);
        Assert.Equal("Hadar.exe", new FolderPackage(AppIdentity.App).Executable);
        Assert.Equal("Hadar.next.exe", new FolderPackage(AppIdentity.App).Candidate);
    }

    [Fact]
    public async Task Both_sources_down_leaves_no_update_and_no_error()
    {
        var service = new UpdateService(new HttpClient(new Missing()), AppIdentity.App);
        Assert.Null(await service.CheckAsync(default));
        Assert.True(service.Failed);
    }

    [Fact]
    public void Choices_are_off_at_first_saved_and_survive_a_damaged_file()
    {
        Assert.Equal(new AppSettings(), AppSettings.Load(_dir));
        Assert.False(new AppSettings().AutoUpdate || new AppSettings().Beta);
        var chosen = new AppSettings(true, true, DebugMode.Until(DateTimeOffset.Now), "1.2.3");
        chosen.Save(_dir);
        Assert.Equal(chosen, AppSettings.Load(_dir));
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{");
        Assert.Equal(new AppSettings(), AppSettings.Load(_dir));
    }

    [Fact]
    public void Version_files_in_the_repository_are_valid()
    {
        foreach (var (name, address) in new[] { ("version.json", AppIdentity.App.GitHubFeed), ("version.gitlab.json", AppIdentity.App.GitLabFeed) })
        {
            var bytes = File.ReadAllBytes(Path.Combine(Repository(), name));
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, name + " must have no BOM");
            new UpdateFeed(new HttpClient(), AppIdentity.App, new Uri(address)).Validate(System.Text.Json.JsonSerializer.Deserialize(bytes, KitJson.Default.AppRelease)!);
        }
    }

    [Fact]
    public void Every_text_in_the_code_exists_and_none_is_left_over()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Repository(), "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]")).ToList();
        var used = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?:Say\(""|Word Key=)([\w.]+)")).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.True(used.Count > 25);
        Assert.DoesNotContain(used, key => Say(key) == key);
        var own = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(Repository(), "src/Hadar.Core/lang/he.json")), KitJson.Default.DictionaryStringString)!;
        Assert.DoesNotContain(own.Keys, key => !used.Contains(key));
    }

    private sealed class Missing : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }
}
