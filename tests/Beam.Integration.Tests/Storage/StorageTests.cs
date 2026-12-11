using System.Text;
using System.Text.Json;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Settings;
using Beam.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Storage;

public sealed class AppPathsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ProfileRoot_RedirectsEveryLocation()
    {
        var exe = Directory.CreateDirectory(_temp.Combine("exe")).FullName;
        var root = _temp.Combine("profile");

        var paths = new AppPaths(exe, root);

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(root, "Roaming"), paths.RoamingDirectory);
        Assert.Equal(Path.Combine(root, "Roaming", "settings.json"), paths.SettingsFile);
        Assert.False(paths.SettingsUseFallbackLocation);
        Assert.Equal(Path.Combine(root, "Local"), paths.DataDirectory);
        Assert.Equal(Path.Combine(root, "Local", "History"), paths.HistoryDirectory);
        Assert.Equal(Path.Combine(root, "Local", "Logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(root, "Local", "Crashes"), paths.CrashDirectory);
        Assert.Equal(Path.Combine(root, "Local", "Temp"), paths.TempDirectory);
        Assert.Equal(Path.Combine(root, "Pictures"), paths.DefaultSaveFolder);
        Assert.Equal(exe, paths.ExecutableDirectory);
    }

    [Fact]
    public void InstalledMarker_MakesBuildNonPortable()
    {
        var exe = Directory.CreateDirectory(_temp.Combine("exe")).FullName;
        File.WriteAllText(Path.Combine(exe, AppPaths.InstalledMarkerFile), string.Empty);
        var root = _temp.Combine("profile");

        var paths = new AppPaths(exe, root);

        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(root, "Roaming", "settings.json"), paths.SettingsFile);
    }

    [Fact]
    public void PortableWritableExeDirectory_KeepsSettingsBesideExe_AndLeavesNoProbeFile()
    {
        var exe = Directory.CreateDirectory(_temp.Combine("exe")).FullName;

        var paths = new AppPaths(exe, profileRoot: null);

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(exe, AppPaths.PortableSettingsFile), paths.SettingsFile);
        Assert.False(paths.SettingsUseFallbackLocation);
        Assert.Empty(Directory.EnumerateFileSystemEntries(exe));
    }

    [Fact]
    public void PortableUnwritableExeDirectory_FallsBackToAppData()
    {
        var missing = _temp.Combine("does-not-exist");

        var paths = new AppPaths(missing, profileRoot: "   ");

        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Beam");
        Assert.True(paths.IsPortable);
        Assert.True(paths.SettingsUseFallbackLocation);
        Assert.Equal(Path.Combine(appData, "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Beam"), paths.DataDirectory);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void InstalledWithoutProfileRoot_UsesAppDataWithoutFallbackFlag()
    {
        var exe = Directory.CreateDirectory(_temp.Combine("exe")).FullName;
        File.WriteAllText(Path.Combine(exe, AppPaths.InstalledMarkerFile), string.Empty);

        var paths = new AppPaths(exe, profileRoot: null);

        Assert.False(paths.IsPortable);
        Assert.False(paths.SettingsUseFallbackLocation);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Beam", "settings.json"), paths.SettingsFile);
    }
}

public sealed class AtomicFileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Write_CreatesMissingDirectories_AndReplacesExistingContent()
    {
        var path = _temp.Combine("a", "b", "file.json");

        await AtomicFile.WriteAllBytesAsync(path, "first"u8.ToArray());
        await AtomicFile.WriteAllBytesAsync(path, "second, longer"u8.ToArray());

        Assert.Equal("second, longer", await File.ReadAllTextAsync(path));
        Assert.Equal(new[] { "file.json" }, Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
    }

    [Fact]
    public async Task CancelledWrite_LeavesOriginalIntactAndNoTempFile()
    {
        var path = _temp.Combine("file.json");
        await File.WriteAllTextAsync(path, "original");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AtomicFile.WriteAllBytesAsync(path, "new"u8.ToArray(), cts.Token));

        Assert.Equal("original", await File.ReadAllTextAsync(path));
        Assert.Equal(new[] { "file.json" }, Directory.GetFiles(_temp.Path).Select(Path.GetFileName));
    }
}

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;

    public JsonSettingsStoreTests()
    {
        _paths = new AppPaths(Directory.CreateDirectory(_temp.Combine("exe")).FullName, _temp.Combine("profile"));
    }

    public void Dispose() => _temp.Dispose();

    private JsonSettingsStore NewStore() => new(_paths, NullLogger<JsonSettingsStore>.Instance);

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var store = NewStore();

        Assert.Equal(new BeamSettings(), store.Load());
        Assert.Null(store.RecoveredCorruptFile);
        Assert.False(File.Exists(_paths.SettingsFile));
    }

    [Fact]
    public async Task SaveThenLoad_RoundTripsAllSections()
    {
        var settings = new BeamSettings
        {
            Theme = ThemePreference.Dark,
            HistoryMaxCount = 42,
            SaveFolder = @"D:\Shots",
            Hotkeys = new HotkeySettings { CaptureRegion = "Ctrl+Shift+S", CaptureFreeform = "Ctrl+Shift+F" },
            Watermark = new WatermarkSettings { Text = "Beam", Position = WatermarkPosition.Center, Opacity = 0.25 },
            Cloud = new CloudSettings { Provider = CloudProviderKind.R2Direct, R2AccountId = "acct", R2Bucket = "bucket", R2PresignedExpiryDays = 3 },
            Privacy = new PrivacySettings { CrashReportingEnabled = true },
        };

        await NewStore().SaveAsync(settings);
        var loaded = NewStore().Load();

        Assert.Equal(settings, loaded);
        using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(_paths.SettingsFile));
        Assert.Equal(JsonValueKind.String, doc.RootElement.GetProperty("theme").ValueKind);
        Assert.Equal(42, doc.RootElement.GetProperty("historyMaxCount").GetInt32());
    }

    [Fact]
    public void Load_AcceptsCommentsTrailingCommasAndUnknownProperties()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.SettingsFile)!);
        File.WriteAllText(_paths.SettingsFile, """
            {
              // edited by hand
              "theme": "Light",
              "futureSetting": { "x": 1 },
              "historyMaxCount": 77,
            }
            """);

        var loaded = NewStore().Load();

        Assert.Equal(ThemePreference.Light, loaded.Theme);
        Assert.Equal(77, loaded.HistoryMaxCount);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaultsAndKeepsBackup()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.SettingsFile)!);
        const string garbage = "{ \"theme\": \"Dark\", ";
        File.WriteAllText(_paths.SettingsFile, garbage);
        var store = NewStore();

        var loaded = store.Load();

        Assert.Equal(new BeamSettings(), loaded);
        Assert.NotNull(store.RecoveredCorruptFile);
        Assert.StartsWith(_paths.SettingsFile + ".corrupt-", store.RecoveredCorruptFile, StringComparison.Ordinal);
        Assert.Equal(garbage, File.ReadAllText(store.RecoveredCorruptFile));
        Assert.False(File.Exists(_paths.SettingsFile));
    }
}

public sealed class JsonHistoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2024, 5, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;

    public JsonHistoryStoreTests()
    {
        _paths = new AppPaths(Directory.CreateDirectory(_temp.Combine("exe")).FullName, _temp.Combine("profile"));
    }

    public void Dispose() => _temp.Dispose();

    private string IndexPath => Path.Combine(_paths.HistoryDirectory, JsonHistoryStore.IndexFileName);

    private JsonHistoryStore NewStore() => new(_paths, NullLogger<JsonHistoryStore>.Instance);

    private static byte[] Png(int width = 3, int height = 2) => PngCodec.Encode(new PixelBuffer(width, height));

    private static HistoryEntry Entry(string id, DateTimeOffset createdAt) =>
        new() { Id = id, FileName = string.Empty, CreatedAt = createdAt, Width = 3, Height = 2 };

    [Fact]
    public async Task Add_WritesPngAndIndex_AndANewInstanceReloadsNewestFirst()
    {
        var png = Png();
        using (var store = NewStore())
        {
            var changed = 0;
            store.Changed += (_, _) => changed++;
            var a = await store.AddAsync(png, Entry("a", T0));
            var b = await store.AddAsync(png, Entry("b", T0.AddMinutes(1)));

            Assert.Equal(2, changed);
            Assert.Matches("^Screenshot_.+\\.png$", a.FileName);
            Assert.Equal(png.LongLength, a.SizeBytes);
            Assert.Equal(png, await File.ReadAllBytesAsync(store.GetImagePath(b)));
            Assert.True(File.Exists(IndexPath));
        }

        using var reloaded = NewStore();
        var entries = await reloaded.GetEntriesAsync();
        Assert.Equal(new[] { "b", "a" }, entries.Select(e => e.Id));
    }

    [Fact]
    public async Task Add_SameTimestamp_GetsDistinctFileNames()
    {
        using var store = NewStore();

        var a = await store.AddAsync(Png(), Entry("a", T0));
        var b = await store.AddAsync(Png(), Entry("b", T0));
        var c = await store.AddAsync(Png(), Entry("c", T0));

        Assert.Equal(3, new[] { a.FileName, b.FileName, c.FileName }.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(3, Directory.GetFiles(_paths.HistoryDirectory, "Screenshot_*.png").Length);
    }

    [Fact]
    public async Task Update_PersistsChangesButNeverTheFileName()
    {
        using (var store = NewStore())
        {
            var stored = await store.AddAsync(Png(), Entry("a", T0));
            await store.UpdateAsync(stored with { FileName = @"..\evil.png", CopiedToClipboard = true, SavedPath = @"D:\out.png" });
        }

        using var reloaded = NewStore();
        var entry = Assert.Single(await reloaded.GetEntriesAsync());
        Assert.Matches("^Screenshot_.+\\.png$", entry.FileName);
        Assert.True(entry.CopiedToClipboard);
        Assert.Equal(@"D:\out.png", entry.SavedPath);
    }

    [Fact]
    public async Task Remove_DeletesImageAndEntry()
    {
        using var store = NewStore();
        var stored = await store.AddAsync(Png(), Entry("a", T0));
        var path = store.GetImagePath(stored);

        await store.RemoveAsync("a");

        Assert.False(File.Exists(path));
        Assert.Empty(await store.GetEntriesAsync());
    }

    [Fact]
    public async Task CorruptIndex_IsBackedUpAndRebuiltFromPngFiles()
    {
        using (var store = NewStore())
        {
            await store.AddAsync(Png(5, 4), Entry("a", T0));
            await store.AddAsync(Png(5, 4), Entry("b", T0.AddMinutes(1)));
        }

        await File.WriteAllTextAsync(IndexPath, "{ \"entries\": [ {");

        using var reloaded = NewStore();
        var entries = await reloaded.GetEntriesAsync();

        Assert.Equal(2, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.Equal(5, e.Width);
            Assert.Equal(4, e.Height);
            Assert.True(File.Exists(reloaded.GetImagePath(e)));
        });
        Assert.Single(Directory.GetFiles(_paths.HistoryDirectory, "index.json.corrupt-*"));
    }

    [Fact]
    public async Task EntriesWhoseFilesVanished_AreDroppedAndIndexResaved()
    {
        using (var store = NewStore())
        {
            var a = await store.AddAsync(Png(), Entry("a", T0));
            await store.AddAsync(Png(), Entry("b", T0.AddMinutes(1)));
            File.Delete(store.GetImagePath(a));
        }

        using (var reloaded = NewStore())
        {
            Assert.Equal("b", Assert.Single(await reloaded.GetEntriesAsync()).Id);
        }

        var index = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(IndexPath));
        Assert.Equal(1, index.GetProperty("entries").GetArrayLength());
    }

    [Theory]
    [InlineData("""{ "id": "bad", "fileName": "..\\outside.png", "createdAt": "2024-05-01T12:00:00+00:00" }""")]
    [InlineData("""{ "id": "bad", "fileName": "C:\\Windows\\win.ini", "createdAt": "2024-05-01T12:00:00+00:00" }""")]
    [InlineData("""{ "id": "bad", "fileName": "", "createdAt": "2024-05-01T12:00:00+00:00" }""")]
    [InlineData("""{ "id": "bad", "fileName": null, "createdAt": "2024-05-01T12:00:00+00:00" }""")]
    [InlineData("null")]
    public async Task IndexEntriesWithUnsafeOrMissingFileNames_AreDropped(string badEntryJson)
    {
        Directory.CreateDirectory(_paths.HistoryDirectory);
        var outside = Path.Combine(_paths.DataDirectory, "outside.png");
        await File.WriteAllTextAsync(outside, "not mine");
        await File.WriteAllBytesAsync(Path.Combine(_paths.HistoryDirectory, "Screenshot_ok.png"), Png());
        await File.WriteAllTextAsync(IndexPath, $$"""
            { "schemaVersion": 1, "entries": [
              {{badEntryJson}},
              { "id": "ok", "fileName": "Screenshot_ok.png", "createdAt": "2024-05-01T12:00:00+00:00" }
            ] }
            """);

        using var store = NewStore();
        var entries = await store.GetEntriesAsync();

        Assert.Equal("ok", Assert.Single(entries).Id);
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void GetImagePath_RejectsNamesOutsideTheHistoryFolder()
    {
        using var store = NewStore();

        Assert.Throws<InvalidDataException>(() => store.GetImagePath(Entry("x", T0) with { FileName = @"..\x.png" }));
        Assert.Throws<InvalidDataException>(() => store.GetImagePath(Entry("x", T0) with { FileName = @"sub\x.png" }));
        Assert.Equal(Path.Combine(_paths.HistoryDirectory, "x.png"), store.GetImagePath(Entry("x", T0) with { FileName = "x.png" }));
    }

    [Fact]
    public async Task Cleanup_RemovesExpiredAndExcessEntriesWithTheirFiles()
    {
        using var store = NewStore();
        var old = await store.AddAsync(Png(), Entry("old", T0.AddDays(-40)));
        await store.AddAsync(Png(), Entry("mid", T0.AddDays(-2)));
        var excess = await store.AddAsync(Png(), Entry("excess", T0.AddDays(-3)));
        await store.AddAsync(Png(), Entry("new", T0.AddDays(-1)));
        var oldPath = store.GetImagePath(old);
        var excessPath = store.GetImagePath(excess);

        var removed = await store.CleanupAsync(T0, TimeSpan.FromDays(30), maxCount: 2);

        Assert.Equal(2, removed);
        Assert.Equal(new[] { "new", "mid" }, (await store.GetEntriesAsync()).Select(e => e.Id));
        Assert.False(File.Exists(oldPath));
        Assert.False(File.Exists(excessPath));
    }

    [Fact]
    public async Task Index_IsWrittenAsCamelCaseJson()
    {
        using var store = NewStore();
        await store.AddAsync(Png(), Entry("a", T0));

        var text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(IndexPath));
        using var doc = JsonDocument.Parse(text);
        var entry = doc.RootElement.GetProperty("entries")[0];
        Assert.Equal(HistoryIndex.CurrentSchemaVersion, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("a", entry.GetProperty("id").GetString());
        Assert.StartsWith("Screenshot_", entry.GetProperty("fileName").GetString(), StringComparison.Ordinal);
    }
}
