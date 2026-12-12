using Lens.Abstractions;
using Xunit;

namespace Lens.Abstractions.Tests;

public class LensDiagnosticsSnapshotTests
{
    [Fact]
    public void Constructor_SetsPackageId()
    {
        var snapshot = new LensDiagnosticsSnapshot("JwtLens");

        Assert.Equal("JwtLens", snapshot.PackageId);
    }

    [Fact]
    public void Constructor_ThrowsForNullPackageId()
    {
        Assert.Throws<ArgumentNullException>(() => new LensDiagnosticsSnapshot(null!));
    }

    [Fact]
    public void Timestamp_DefaultsToUtcNow()
    {
        var before = DateTimeOffset.UtcNow;
        var snapshot = new LensDiagnosticsSnapshot("TestLens");
        var after = DateTimeOffset.UtcNow;

        Assert.InRange(snapshot.Timestamp, before, after);
    }

    [Fact]
    public void Data_DefaultsToEmptyDictionary()
    {
        var snapshot = new LensDiagnosticsSnapshot("TestLens");

        Assert.NotNull(snapshot.Data);
        Assert.Empty(snapshot.Data);
    }

    [Fact]
    public void EventCount_DefaultsToZero()
    {
        var snapshot = new LensDiagnosticsSnapshot("TestLens");

        Assert.Equal(0, snapshot.EventCount);
    }

    [Fact]
    public void Sections_DefaultsToNull_AndDoesNotAffectData()
    {
        var snapshot = new LensDiagnosticsSnapshot("TestLens") { Data = new() { ["k"] = "v" } };

        Assert.Null(snapshot.Sections);
        Assert.Equal("v", snapshot.Data["k"]);
    }

    [Fact]
    public void Sections_CanBeSet()
    {
        var section = new LensSection("Policies", ["Name", "Result"], [["Default", "Allowed"]]);
        var snapshot = new LensDiagnosticsSnapshot("TestLens") { Sections = [section] };

        var s = Assert.Single(snapshot.Sections!);
        Assert.Equal("Policies", s.Title);
        Assert.Equal(["Name", "Result"], s.Columns);
        Assert.Equal("Allowed", s.Rows[0][1]);
    }

    [Fact]
    public void LensSection_ThrowsForNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new LensSection(null!, [], []));
        Assert.Throws<ArgumentNullException>(() => new LensSection("t", null!, []));
        Assert.Throws<ArgumentNullException>(() => new LensSection("t", [], null!));
    }
}
