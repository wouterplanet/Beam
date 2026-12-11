using System.Text.Json;
using Beam.Core.History;
using Beam.Core.Serialization;
using Beam.Infrastructure.Maintenance;
using Beam.Infrastructure.Shell;
using Beam.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Maintenance;

/// <summary>
/// The cleaner removes real HKCU values (Run key, AppUserModelId); each test snapshots and restores them.
/// </summary>
[Collection(SharedUserStateCollection.Name)]
public sealed class UninstallCleanerTests : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AumidKey = @"Software\Classes\AppUserModelId\" + AppUserModel.Id;
    private readonly TempDirectory _temp = new();
    private readonly RegistryValueSnapshot _run = new(RunKey, RunKeyStartupRegistration.ValueName);
    private readonly RegistryKeySnapshot _aumid = new(AumidKey);
    private readonly InMemoryCredentialStore _credentials = new();
    private readonly FakeShortcutService _shortcut = new();
    private readonly AppPaths _paths;

    public UninstallCleanerTests()
    {
        _paths = new AppPaths(Directory.CreateDirectory(_temp.Combine("exe")).FullName, _temp.Combine("profile"));
    }

    public void Dispose()
    {
        _run.Dispose();
        _aumid.Dispose();
        _temp.Dispose();
    }

    private UninstallCleaner CreateCleaner() => new(_paths, _credentials, _shortcut, NullLogger<UninstallCleaner>.Instance);

    private static string Write(string path, string content = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Run_RemovesBeamOwnedDataAndRegistration_ButKeepsExportsAndUserFiles()
    {
        var exe = _paths.ExecutableDirectory;
        var owned = new[]
        {
            Write(Path.Combine(exe, AppPaths.PortableSettingsFile)),
            Write(Path.Combine(exe, AppPaths.PortableSettingsFile + ".corrupt-20240101000000")),
            Write(Path.Combine(_paths.RoamingDirectory, "settings.json")),
            Write(Path.Combine(_paths.RoamingDirectory, "settings.json.corrupt-20240101000000")),
            Write(Path.Combine(_paths.HistoryDirectory, "Screenshot_2024-05-01_120000.png")),
            Write(Path.Combine(_paths.HistoryDirectory, "Screenshot_2024-05-01_120001.png")),
            Write(Path.Combine(_paths.HistoryDirectory, "index.json.corrupt-20240101000000")),
            Write(Path.Combine(_paths.HistoryDirectory, ".index.json.abcd1234.tmp")),
            Write(Path.Combine(_paths.LogsDirectory, "beam-20240501.log")),
            Write(Path.Combine(_paths.CrashDirectory, "crash-abc.json")),
            Write(Path.Combine(_paths.TempDirectory, "share", "Screenshot_shared.png")),
            Write(Path.Combine(_paths.DataDirectory, UninstallCleaner.NotificationIconFile)),
        };
        var exportInHistory = Write(Path.Combine(_paths.HistoryDirectory, "Screenshot_saved.png"));
        var exportInPictures = Write(Path.Combine(_paths.DefaultSaveFolder, "Screenshot_export.png"));
        var userFiles = new[]
        {
            Write(Path.Combine(exe, "Beam.exe")),
            Write(Path.Combine(_paths.HistoryDirectory, "notes.txt")),
            Write(Path.Combine(_paths.LogsDirectory, "other.log")),
        };
        var index = Path.Combine(_paths.HistoryDirectory, JsonHistoryStore.IndexFileName);
        File.WriteAllBytes(index, JsonSerializer.SerializeToUtf8Bytes(
            new HistoryIndex
            {
                Entries =
                [
                    new HistoryEntry { Id = "1", FileName = "Screenshot_2024-05-01_120000.png", SavedPath = exportInHistory },
                    new HistoryEntry { Id = "2", FileName = "Screenshot_2024-05-01_120001.png", SavedPath = exportInPictures },
                ],
            },
            BeamJsonContext.Default.HistoryIndex));
        _credentials.Write("Beam:R2SecretAccessKey", "a");
        _credentials.Write("Beam:GatewayApiKey", "b");
        _run.Set("\"C:\\BeamTest\\does-not-exist\\Beam.exe\" --background");
        _aumid.Create("DisplayName", "Beam integration test");

        var result = CreateCleaner().Run();

        Assert.Empty(result.Errors);
        Assert.Equal(owned.Length + 1, result.DeletedFiles);
        Assert.Equal(2, result.DeletedCredentials);
        Assert.Equal(new[] { exportInHistory }, result.PreservedFiles);
        Assert.All(owned, f => Assert.False(File.Exists(f), f));
        Assert.False(File.Exists(index));
        Assert.True(File.Exists(exportInHistory));
        Assert.True(File.Exists(exportInPictures));
        Assert.All(userFiles, f => Assert.True(File.Exists(f), f));
        Assert.False(Directory.Exists(_paths.CrashDirectory));
        Assert.False(Directory.Exists(_paths.TempDirectory));
        Assert.False(Directory.Exists(_paths.RoamingDirectory));
        Assert.True(Directory.Exists(_paths.HistoryDirectory));
        Assert.Empty(_credentials.Secrets);
        Assert.Equal(1, _shortcut.RemoveCalls);
        Assert.Null(_run.Current);
        Assert.False(_aumid.Exists);
    }

    [Fact]
    public void Run_OnACleanProfile_IsANoOp()
    {
        var result = CreateCleaner().Run();

        Assert.Empty(result.Errors);
        Assert.Equal(0, result.DeletedFiles);
        Assert.Equal(0, result.DeletedCredentials);
        Assert.Empty(result.PreservedFiles);
        Assert.True(Directory.Exists(_paths.ExecutableDirectory));
    }

    [Fact]
    public void Run_WithCorruptIndex_StillCleansUp()
    {
        var shot = Write(Path.Combine(_paths.HistoryDirectory, "Screenshot_1.png"));
        Write(Path.Combine(_paths.HistoryDirectory, JsonHistoryStore.IndexFileName), "{ not json");

        var result = CreateCleaner().Run();

        Assert.Empty(result.Errors);
        Assert.Equal(2, result.DeletedFiles);
        Assert.False(File.Exists(shot));
        Assert.False(Directory.Exists(_paths.DataDirectory));
    }
}

[Collection(SharedUserStateCollection.Name)]
public sealed class RunKeyStartupRegistrationTests : IDisposable
{
    private readonly RegistryValueSnapshot _run = new(@"Software\Microsoft\Windows\CurrentVersion\Run", RunKeyStartupRegistration.ValueName);

    public void Dispose() => _run.Dispose();

    [Fact]
    public void EnableDisable_WritesQuotedBackgroundCommand()
    {
        var startup = new RunKeyStartupRegistration(@"C:\Program Files\Beam Test\Beam.exe");

        startup.SetEnabled(true);

        Assert.True(startup.IsEnabled);
        Assert.Equal("\"C:\\Program Files\\Beam Test\\Beam.exe\" --background", _run.Current);
        Assert.False(new RunKeyStartupRegistration(@"D:\Other\Beam.exe").IsEnabled);

        startup.SetEnabled(false);

        Assert.False(startup.IsEnabled);
        Assert.Null(_run.Current);
    }

    [Fact]
    public void Remove_DeletesValueRegardlessOfTarget()
    {
        _run.Set("\"D:\\Elsewhere\\Beam.exe\" --background");

        RunKeyStartupRegistration.Remove();
        RunKeyStartupRegistration.Remove();

        Assert.Null(_run.Current);
    }
}

public sealed class DesktopShortcutServiceTests : IDisposable
{
    private readonly TempDirectory _desktop = new();

    public void Dispose() => _desktop.Dispose();

    [Fact]
    public void CreateAndRemove_ManagesAShellLinkOnTheGivenDesktop()
    {
        var service = new DesktopShortcutService(Environment.ProcessPath!, _desktop.Path);
        Assert.False(service.Exists);

        service.Create();

        Assert.True(service.Exists);
        Assert.Equal(Path.Combine(_desktop.Path, DesktopShortcutService.ShortcutFileName), service.ShortcutPath);
        var header = File.ReadAllBytes(service.ShortcutPath).AsSpan(0, 20).ToArray();
        Assert.Equal(new byte[] { 0x4C, 0, 0, 0, 0x01, 0x14, 0x02, 0, 0, 0, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46 }, header);

        service.Remove();
        service.Remove();

        Assert.False(service.Exists);
    }
}
