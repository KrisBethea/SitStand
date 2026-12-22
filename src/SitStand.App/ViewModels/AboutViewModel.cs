using SitStand.Core;

namespace SitStand.App.ViewModels;

/// <summary>
/// What the About window shows. Version, commit, copyright and description come from the build (see
/// Directory.Build.props), so a release only changes the version there.
/// </summary>
public sealed class AboutViewModel(BuildInfo build, string platform) : ViewModelBase
{
    public const string RepositoryUrl = "https://github.com/KrisBethea/SitStand";

    public AboutViewModel() : this(BuildInfo.For(typeof(AboutViewModel).Assembly), PlatformDescription.Current) { }

    public string Version => build.Version;
    public bool IsDevelopmentBuild => !build.IsOfficialRelease;

    public string Commit => build.ShortCommit ?? "not recorded";
    public string CommitDetail => build.Commit is { } full
        ? full
        : "Built outside a Git checkout, so no commit was recorded.";

    public string Platform => platform;
    public string Description => build.Description;
    public string Copyright => build.Copyright;

    public Uri Repository { get; } = new(RepositoryUrl);
    public string RepositoryText => RepositoryUrl["https://".Length..];
}
