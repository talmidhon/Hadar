namespace Hadar.Core;

public static class Distribution
{
    public const string Repository = "talmidhon/Hadar";
    public const string UpdateFeed = "https://raw.githubusercontent.com/" + Repository + "/main/version.json";
    // Used only when GitHub cannot be reached. tools/PublishBackup.ps1 fills it.
    public const string BackupFeed = "https://gitlab.com/" + Repository + "/-/raw/main/version.gitlab.json";
}
