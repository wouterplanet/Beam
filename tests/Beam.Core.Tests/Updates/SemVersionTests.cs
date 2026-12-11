using Beam.Core.Updates;

namespace Beam.Core.Tests.Updates;

public class SemVersionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3, "")]
    [InlineData("v0.10.0", 0, 10, 0, "")]
    [InlineData(" V2.0.1-rc.1 ", 2, 0, 1, "rc.1")]
    [InlineData("1.0.0-alpha-1.x+build.5", 1, 0, 0, "alpha-1.x")]
    [InlineData("3.4.5+sha.abc", 3, 4, 5, "")]
    public void TryParse_AcceptsValidVersions(string text, int major, int minor, int patch, string pre)
    {
        Assert.True(SemVersion.TryParse(text, out var v));
        Assert.Equal(new SemVersion(major, minor, patch, pre), v);
        Assert.Equal(pre.Length > 0, v.IsPrerelease);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-alpha..1")]
    [InlineData("1.2.3-al_pha")]
    [InlineData("1.2.x")]
    [InlineData("-1.2.3")]
    [InlineData("1.2.99999999999")]
    [InlineData("vv1.2.3")]
    public void TryParse_RejectsInvalidVersions(string? text)
    {
        Assert.False(SemVersion.TryParse(text, out _));
    }

    [Fact]
    public void Parse_ThrowsFormatExceptionForInvalidInput()
    {
        Assert.Throws<FormatException>(() => SemVersion.Parse("latest"));
    }

    [Fact]
    public void CompareTo_FollowsSemVerPrecedence()
    {
        string[] ordered =
        [
            "0.9.9",
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
            "1.0.1",
            "1.1.0",
            "1.10.0",
            "2.0.0-0",
            "2.0.0",
        ];

        for (var i = 0; i < ordered.Length; i++)
        {
            for (var j = 0; j < ordered.Length; j++)
            {
                var a = SemVersion.Parse(ordered[i]);
                var b = SemVersion.Parse(ordered[j]);
                Assert.True(Math.Sign(a.CompareTo(b)) == i.CompareTo(j), $"{a} vs {b}");
            }
        }
    }

    [Fact]
    public void BuildMetadata_IsIgnoredForPrecedence()
    {
        Assert.Equal(0, SemVersion.Parse("1.2.3+a").CompareTo(SemVersion.Parse("1.2.3+b")));
        Assert.Equal(SemVersion.Parse("1.2.3+a"), SemVersion.Parse("1.2.3"));
    }

    [Fact]
    public void ToString_OmitsPrefixAndBuild()
    {
        Assert.Equal("1.2.3-rc.1", SemVersion.Parse("v1.2.3-rc.1+build").ToString());
    }
}

public class UpdatePolicyTests
{
    private static UpdateInfo Release(string version) =>
        new(SemVersion.Parse(version), new Uri("https://github.com/wouterplanet/Beam/releases/tag/v" + version), "Beam " + version);

    [Theory]
    [InlineData("1.0.0", "1.0.1", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.2.0", "1.1.9", false)]
    [InlineData("1.0.0", "1.1.0-beta.1", false)]
    [InlineData("1.1.0-beta.1", "1.1.0-beta.2", true)]
    [InlineData("1.1.0-beta.1", "1.1.0", true)]
    [InlineData("1.1.0-beta.2", "1.1.0-beta.1", false)]
    public void IsNewer_OffersPrereleasesOnlyToPrereleaseBuilds(string current, string latest, bool expected)
    {
        Assert.Equal(expected, UpdatePolicy.IsNewer(SemVersion.Parse(current), Release(latest)));
    }

    [Fact]
    public void IsNewer_FalseWithoutRelease()
    {
        Assert.False(UpdatePolicy.IsNewer(SemVersion.Parse("0.1.0"), null));
    }
}
