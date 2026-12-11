using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Settings;
using Beam.Core.Tests.TestDoubles;

namespace Beam.Core.Tests.History;

public class HistoryRetentionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    private static HistoryEntry Entry(string id, TimeSpan age) =>
        new() { Id = id, FileName = id + ".png", CreatedAt = Now - age };

    [Fact]
    public void RemovesOldestBeyondMaxCount()
    {
        var entries = Enumerable.Range(0, 6).Select(i => Entry("e" + i, TimeSpan.FromMinutes(i))).ToList();

        var removed = HistoryRetentionPolicy.SelectForRemoval(entries, Now, TimeSpan.FromDays(30), 4);

        Assert.Equal(new[] { "e4", "e5" }, removed.Select(e => e.Id));
    }

    [Fact]
    public void RemovesEntriesOlderThanMaxAgeEvenUnderCount()
    {
        var entries = new[]
        {
            Entry("fresh", TimeSpan.FromDays(1)),
            Entry("edge", TimeSpan.FromDays(30)),
            Entry("old", TimeSpan.FromDays(30) + TimeSpan.FromSeconds(1)),
        };

        var removed = HistoryRetentionPolicy.SelectForRemoval(entries, Now, TimeSpan.FromDays(30), 100);

        Assert.Equal("old", Assert.Single(removed).Id);
    }

    [Fact]
    public void ExpiredEntriesDoNotConsumeCountSlots()
    {
        var entries = new[]
        {
            Entry("a", TimeSpan.FromDays(40)),
            Entry("b", TimeSpan.FromHours(1)),
            Entry("c", TimeSpan.FromHours(2)),
        };

        var removed = HistoryRetentionPolicy.SelectForRemoval(entries, Now, TimeSpan.FromDays(30), 2);

        Assert.Equal("a", Assert.Single(removed).Id);
    }

    [Fact]
    public void TiesAreBrokenByIdDeterministically()
    {
        var entries = new[] { Entry("a", TimeSpan.Zero), Entry("c", TimeSpan.Zero), Entry("b", TimeSpan.Zero) };

        var removed = HistoryRetentionPolicy.SelectForRemoval(entries, Now, TimeSpan.FromDays(30), 1);

        Assert.Equal(new[] { "b", "a" }, removed.Select(e => e.Id));
    }

    [Fact]
    public void NegativeMaxCountRemovesEverything()
    {
        var entries = new[] { Entry("a", TimeSpan.Zero), Entry("b", TimeSpan.Zero) };

        Assert.Equal(2, HistoryRetentionPolicy.SelectForRemoval(entries, Now, TimeSpan.FromDays(30), -5).Count);
    }
}

public class ScreenshotFileNamerTests
{
    private static readonly DateTime Time = new(2026, 12, 10, 9, 42, 15, DateTimeKind.Local);

    [Fact]
    public void UsesInvariantTimestampFormat()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");
            Assert.Equal("Screenshot_2026-12-10_094215.png", ScreenshotFileNamer.Create(Time, _ => false));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void AppendsCollisionSuffixes()
    {
        var existing = new HashSet<string> { "Screenshot_2026-12-10_094215.png", "Screenshot_2026-12-10_094215_2.png" };

        Assert.Equal("Screenshot_2026-12-10_094215_3.png", ScreenshotFileNamer.Create(Time, existing.Contains));
    }

    [Fact]
    public void SuffixCountsBeyondNine()
    {
        var existing = new HashSet<string> { "Screenshot_2026-12-10_094215.png" };
        for (var i = 2; i <= 10; i++)
        {
            existing.Add($"Screenshot_2026-12-10_094215_{i}.png");
        }

        Assert.Equal("Screenshot_2026-12-10_094215_11.png", ScreenshotFileNamer.Create(Time, existing.Contains));
    }
}

public sealed class HistoryServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Record_SameImageInSessionUpdatesExistingEntry()
    {
        var store = new DirectoryHistoryStore(_temp.Path);
        using var settings = TestServices.Settings();
        using var history = TestServices.History(store, settings, _clock);
        var session = Guid.NewGuid();
        var image = Images.Gradient(10, 10);
        var png = PngCodec.Encode(image);

        var first = await history.RecordAsync(session, image, png, e => e with { CopiedToClipboard = true });
        var second = await history.RecordAsync(session, image, png, e => e with { SavedPath = @"C:\x.png" });

        Assert.Equal(first.Id, second.Id);
        Assert.True(second.CopiedToClipboard);
        Assert.Equal(@"C:\x.png", second.SavedPath);
        Assert.Single(await store.GetEntriesAsync());
        Assert.Equal(1, store.UpdateCount);
    }

    [Fact]
    public async Task Record_DifferentSessionOrImageAddsEntries()
    {
        var store = new DirectoryHistoryStore(_temp.Path);
        using var settings = TestServices.Settings();
        using var history = TestServices.History(store, settings, _clock);
        var image = Images.Gradient(10, 10);
        var other = Images.Gradient(11, 10);
        var session = Guid.NewGuid();

        await history.RecordAsync(session, image, PngCodec.Encode(image), e => e);
        await history.RecordAsync(Guid.NewGuid(), image, PngCodec.Encode(image), e => e);
        var third = await history.RecordAsync(session, other, PngCodec.Encode(other), e => e);

        Assert.Equal(3, (await store.GetEntriesAsync()).Count);
        Assert.Equal(11, third.Width);
        Assert.Equal(other.ComputeContentHash(), third.ContentHash);
        Assert.Equal(_clock.Now, third.CreatedAt);
    }

    [Fact]
    public async Task Record_AppliesMaxCountRetention()
    {
        var store = new DirectoryHistoryStore(_temp.Path);
        using var settings = TestServices.Settings(new BeamSettings { HistoryMaxCount = 10 });
        using var history = TestServices.History(store, settings, _clock);
        var cleaned = 0;
        history.CleanedUp += (_, e) => cleaned += e.RemovedCount;

        for (var i = 0; i < 12; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            var image = Images.Gradient(5 + i, 5);
            await history.RecordAsync(Guid.NewGuid(), image, PngCodec.Encode(image), e => e);
        }

        var entries = await store.GetEntriesAsync();
        Assert.Equal(10, entries.Count);
        Assert.Equal(2, cleaned);
        Assert.DoesNotContain(entries, e => e.Width is 5 or 6);
        Assert.Equal(10, Directory.GetFiles(_temp.Path, "*.png").Length);
    }
}
