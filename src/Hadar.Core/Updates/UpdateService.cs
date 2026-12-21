namespace Hadar.Core;

/// <summary>Looks for a newer Hadar (GitHub first, GitLab as backup) and replaces the program folder with the verified one.</summary>
public sealed class UpdateService(HttpClient http, string? root, Version current)

{
    public HttpClient Http => http;
    private Uri? _feed;
    public AppRelease? Offered { get; private set; }

    /// <summary>The folder that holds App\ when Hadar runs from the portable delivery; otherwise null (a development run).</summary>
    public static string? PortableRoot()
    {
        var application = Path.GetDirectoryName(Environment.ProcessPath);
        if (application is null || Path.GetFileName(application) != "App" || !File.Exists(Path.Combine(application, FolderPackage.ManifestName))) return null;
        return Path.GetDirectoryName(application);
    }

    private IEnumerable<Uri> Feeds()
    {
#if DEBUG
        // For testing the update against a local server only.
        if (Environment.GetEnvironmentVariable("HADAR_FEED") is { Length: > 0 } local && Uri.TryCreate(local, UriKind.Absolute, out var own)) { yield return own; yield break; }
#endif
        yield return new Uri(Distribution.UpdateFeed);
        yield return new Uri(Distribution.BackupFeed);
    }

    public async Task<AppRelease?> CheckAsync(CancellationToken token)
    {
        Offered = null;
        foreach (var feed in Feeds())
        {
            try
            {
                Offered = await new AppUpdates(http, feed).CheckAsync(current, token);
                _feed = feed;
                return Offered;
            }
            catch (Exception) when (!token.IsCancellationRequested) { /* try the other source; a failed check never breaks the program */ }
        }
        return null;
    }

    public async Task UpdateAsync(IProgress<TransferProgress> progress, CancellationToken token)
    {
        if (Offered is not { } release || root is null || _feed is null || Version.Parse(release.Version.TrimStart('v')) <= current) throw new InvalidOperationException("אין עדכון זמין.");
        var directory = Path.Combine(root, ".updates");
        var path = await StageAsync(release, directory, progress, token);
        var staging = Path.Combine(directory, "verified-" + Guid.NewGuid().ToString("N"));
        try
        {
            await FolderPackage.ExtractAsync(path, staging, release.Sha256, token);
            var manifest = await FolderPackage.ValidateAsync(staging, token);
            if (Version.Parse(manifest.Version) != Version.Parse(release.Version.TrimStart('v'))) throw new InvalidDataException("גרסת החבילה אינה תואמת למידע ההפצה.");
            token.ThrowIfCancellationRequested();
            PortableAppUpdate.StartReplacement(path, release.Sha256);
        }
        finally
        {
            // This disposable validation copy is never used for replacement or rollback.
            try { if (Directory.Exists(staging)) { FolderPackage.RejectLinks(staging); Directory.Delete(staging, true); } }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }

    // The other source is tried when the file cannot be fetched, and only for the very same file.
    private async Task<string> StageAsync(AppRelease release, string directory, IProgress<TransferProgress> progress, CancellationToken token)
    {
        try { return await new AppUpdates(http, _feed!).StageAsync(release, directory, progress, token); }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            foreach (var feed in Feeds().Where(f => f != _feed))
            {
                try
                {
                    var updates = new AppUpdates(http, feed);
                    var other = await updates.CheckAsync(current, token);
                    if (other is not null && other.Sha256.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                        return await updates.StageAsync(other, directory, progress, token);
                }
                catch (Exception) when (!token.IsCancellationRequested) { }
            }
            throw;
        }
    }
}
