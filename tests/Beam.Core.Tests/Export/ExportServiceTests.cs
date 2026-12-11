using Beam.Core.Export;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Settings;
using Beam.Core.Tests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Core.Tests.Export;

public sealed class ExportServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 10, 9, 42, 15, TimeSpan.Zero));
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeAppPaths _paths;
    private readonly DirectoryHistoryStore _store;

    public ExportServiceTests()
    {
        _paths = new FakeAppPaths(_temp.Path);
        _store = new DirectoryHistoryStore(_temp.Combine("History"));
    }

    private string ExpectedBaseName => ScreenshotFileNamer.BaseName(_clock.Now.LocalDateTime);

    public void Dispose() => _temp.Dispose();

    private ExportService Create(SettingsService settings, HistoryService history) =>
        new(_clipboard, history, settings, _paths, _clock, NullLogger<ExportService>.Instance);

    [Fact]
    public async Task Save_WritesDecodablePngToDefaultFolderWithUniqueNames()
    {
        using var settings = TestServices.Settings();
        using var history = TestServices.History(_store, settings, _clock);
        var export = Create(settings, history);
        var first = Images.Gradient(20, 10);
        var second = Images.Gradient(21, 10, alpha: 128);

        var a = await export.SaveAsync(first, Guid.NewGuid());
        var b = await export.SaveAsync(second, Guid.NewGuid());

        Assert.Equal(_paths.DefaultSaveFolder, export.SaveFolder);
        Assert.Equal(Path.Combine(_paths.DefaultSaveFolder, ExpectedBaseName + ".png"), a.FilePath);
        Assert.Equal(Path.Combine(_paths.DefaultSaveFolder, ExpectedBaseName + "_2.png"), b.FilePath);
        Assert.Equal(first.Data, PngCodec.Decode(File.ReadAllBytes(a.FilePath)).Data);
        Assert.Equal(second.Data, PngCodec.Decode(File.ReadAllBytes(b.FilePath)).Data);
        Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, PngCodec.ListChunks(File.ReadAllBytes(a.FilePath)));
        Assert.Equal(a.FilePath, a.Entry.SavedPath);
        Assert.Equal(b.FilePath, b.Entry.SavedPath);
        Assert.Equal(2, (await _store.GetEntriesAsync()).Count);
    }

    [Fact]
    public async Task Save_UsesConfiguredFolderAndNeverOverwritesExistingFiles()
    {
        var folder = _temp.Combine("Custom Exports");
        Directory.CreateDirectory(folder);
        using var settings = TestServices.Settings(new BeamSettings { SaveFolder = folder });
        using var history = TestServices.History(_store, settings, _clock);
        var export = Create(settings, history);
        var existing = Path.Combine(folder, ExpectedBaseName + ".png");
        File.WriteAllText(existing, "keep me");

        var result = await export.SaveAsync(Images.Gradient(8, 8), Guid.NewGuid());

        Assert.Equal(Path.Combine(folder, ExpectedBaseName + "_2.png"), result.FilePath);
        Assert.Equal("keep me", File.ReadAllText(existing));
    }

    [Fact]
    public async Task Save_SameImageTwiceInSessionKeepsOneHistoryEntryWithLatestPath()
    {
        using var settings = TestServices.Settings();
        using var history = TestServices.History(_store, settings, _clock);
        var export = Create(settings, history);
        var image = Images.Gradient(8, 8);
        var session = Guid.NewGuid();

        var a = await export.SaveAsync(image, session);
        var b = await export.SaveAsync(image, session);

        Assert.NotEqual(a.FilePath, b.FilePath);
        Assert.True(File.Exists(a.FilePath));
        Assert.Equal(b.FilePath, Assert.Single(await _store.GetEntriesAsync()).SavedPath);
    }

    [Fact]
    public async Task Copy_CompletesOnlyAfterClipboardIsSetThenRecordsHistory()
    {
        using var settings = TestServices.Settings();
        using var history = TestServices.History(_store, settings, _clock);
        var export = Create(settings, history);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _clipboard.ImageGate = gate.Task;
        var image = Images.Gradient(16, 9);

        var copy = export.CopyAsync(image, Guid.NewGuid());
        await Task.Delay(200);

        Assert.False(copy.IsCompleted);
        Assert.Empty(_clipboard.Images);
        Assert.Empty(await _store.GetEntriesAsync());

        gate.SetResult();
        var recording = await copy.WaitAsync(TimeSpan.FromSeconds(10));
        var clip = Assert.Single(_clipboard.Images);
        Assert.Same(image, clip.Image);
        Assert.Equal(image.Data, PngCodec.Decode(clip.Png).Data);

        var entry = await recording.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(entry);
        Assert.True(entry.CopiedToClipboard);
        Assert.Null(entry.SavedPath);
        Assert.Equal(entry, Assert.Single(await _store.GetEntriesAsync()));
    }

    [Fact]
    public async Task Copy_HistoryFailureDoesNotFailCopy()
    {
        using var settings = TestServices.Settings();
        using var history = TestServices.History(_store, settings, _clock);
        var export = Create(settings, history);
        _store.FailAdd = new IOException("disk full");

        var recording = await export.CopyAsync(Images.Gradient(4, 4), Guid.NewGuid());

        Assert.Single(_clipboard.Images);
        Assert.Null(await recording);
    }

    [Fact]
    public async Task PrepareShareFile_WritesPngToTempShareFolder()
    {
        using var settings = TestServices.Settings();
        using var history = TestServices.History(_store, settings, _clock);
        var export = Create(settings, history);
        var image = Images.Gradient(6, 6);

        var path = await export.PrepareShareFileAsync(image, Guid.NewGuid());

        Assert.Equal(Path.Combine(_paths.TempDirectory, "share"), Path.GetDirectoryName(path));
        Assert.Equal(image.Data, PngCodec.Decode(File.ReadAllBytes(path)).Data);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while ((await _store.GetEntriesAsync()).Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Null(Assert.Single(await _store.GetEntriesAsync()).SavedPath);
    }
}
