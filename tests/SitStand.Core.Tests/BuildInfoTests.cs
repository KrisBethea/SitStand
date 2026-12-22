using System.Xml.Linq;
using SitStand.Core;

namespace SitStand.Core.Tests;

public class BuildInfoTests
{
    private const string Sha = "08f29ce3de89e2636a557c9f4e182137566193ad";

    [Fact]
    public void Development_build_splits_into_version_and_commit()
    {
        var (version, commit) = BuildInfo.ParseInformationalVersion($"0.3.0-dev+{Sha}");

        Assert.Equal("0.3.0-dev", version);
        Assert.Equal(Sha, commit);
    }

    [Fact]
    public void Official_release_has_no_prerelease_label()
    {
        var release = Build($"0.3.0+{Sha}");
        var development = Build($"0.3.0-dev+{Sha}");

        Assert.True(release.IsOfficialRelease);
        Assert.Equal("0.3.0", release.Version);
        Assert.False(development.IsOfficialRelease);
    }

    [Theory]
    [InlineData("0.3.0-dev")]
    [InlineData("0.3.0-rc.1")]
    public void Any_prerelease_label_is_a_development_build(string informational) =>
        Assert.False(Build(informational).IsOfficialRelease);

    [Fact]
    public void Short_commit_is_the_first_seven_characters()
    {
        Assert.Equal("08f29ce", Build($"0.3.0-dev+{Sha}").ShortCommit);
    }

    [Fact]
    public void Built_outside_git_has_no_commit()
    {
        var build = Build("0.3.0-dev");

        Assert.Equal("0.3.0-dev", build.Version);
        Assert.Null(build.Commit);
        Assert.Null(build.ShortCommit);
    }

    [Fact]
    public void Commit_is_found_after_other_build_metadata()
    {
        // When the informational version already has metadata, the SDK appends the commit after a dot.
        var (version, commit) = BuildInfo.ParseInformationalVersion($"0.3.0-dev+ci.42.{Sha}");

        Assert.Equal("0.3.0-dev", version);
        Assert.Equal(Sha, commit);
    }

    [Theory]
    [InlineData("0.3.0+local")]
    [InlineData("0.3.0+")]
    [InlineData("0.3.0+abc")]
    public void Metadata_that_is_not_a_commit_hash_is_ignored(string informational)
    {
        var (version, commit) = BuildInfo.ParseInformationalVersion(informational);

        Assert.Equal("0.3.0", version);
        Assert.Null(commit);
    }

    [Fact]
    public void Assemblies_carry_the_version_and_identity_from_Directory_Build_props()
    {
        var props = XDocument.Load(Path.Combine(RepoFiles.Root, "Directory.Build.props"));
        string Property(string name) => props.Descendants(name).Single().Value;

        var build = BuildInfo.For(typeof(BuildInfo).Assembly);

        // 0.3.0-dev normally; 0.3.0 if the tests were built with -p:OfficialRelease=true.
        var prefix = Property("VersionPrefix");
        Assert.Contains(build.Version, new[] { $"{prefix}-dev", prefix });
        Assert.Equal(Property("Copyright"), build.Copyright);
        Assert.Equal(Property("Description"), build.Description);
    }

    [Fact]
    public void Builds_from_a_git_checkout_record_the_full_commit()
    {
        // A worktree has a .git file rather than a folder. Source archives have neither and record no commit.
        var gitPath = Path.Combine(RepoFiles.Root, ".git");
        if (!Directory.Exists(gitPath) && !File.Exists(gitPath)) return;

        var commit = BuildInfo.For(typeof(BuildInfo).Assembly).Commit;

        Assert.NotNull(commit);
        Assert.Matches("^[0-9a-f]{40}$", commit);
    }

    private static BuildInfo Build(string informational)
    {
        var (version, commit) = BuildInfo.ParseInformationalVersion(informational);
        return new BuildInfo(version, commit, "", "");
    }
}
