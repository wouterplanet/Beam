using System.Diagnostics;
using System.Runtime.InteropServices;
using Beam.Core.Platform;
using Microsoft.Win32;

namespace Beam.Infrastructure.Shell;

/// <summary>Per-user "start with Windows" via the HKCU Run key (CAP-05). Starts in the tray (--background).</summary>
public sealed class RunKeyStartupRegistration : IStartupRegistration
{
    public const string ValueName = "Beam";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _executable;

    public RunKeyStartupRegistration()
        : this(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Beam.exe"))
    {
    }

    public RunKeyStartupRegistration(string executable)
    {
        _executable = executable;
    }

    public string Command => $"\"{_executable}\" --background";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string s && s.Equals(Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else if (key.GetValue(ValueName) is not null)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>Remove the Run value regardless of the target path (uninstall cleanup).</summary>
    public static void Remove()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

/// <summary>Desktop shortcut that starts a region capture (CAP-04).</summary>
public sealed class DesktopShortcutService : IDesktopShortcutService
{
    public const string ShortcutFileName = "Beam Capture.lnk";
    public const string CaptureArguments = "--capture region";
    private readonly string _executable;
    private readonly string _desktop;

    public DesktopShortcutService()
        : this(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Beam.exe"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))
    {
    }

    public DesktopShortcutService(string executable, string desktopDirectory)
    {
        _executable = executable;
        _desktop = desktopDirectory;
    }

    public string ShortcutPath => Path.Combine(_desktop, ShortcutFileName);

    public bool Exists => File.Exists(ShortcutPath);

    public void Create() => ShellLink.Create(ShortcutPath, _executable, CaptureArguments, "Capture a screenshot with Beam", Path.GetDirectoryName(_executable)!);

    public void Remove()
    {
        if (File.Exists(ShortcutPath))
        {
            File.Delete(ShortcutPath);
        }
    }
}

public sealed class ShellFileLauncher : IFileLauncher
{
    public void OpenFolderAndSelect(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add("/select," + Path.GetFullPath(filePath));
        Process.Start(psi)?.Dispose();
    }

    public void OpenFolder(string folderPath)
    {
        Directory.CreateDirectory(folderPath);
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add(Path.GetFullPath(folderPath));
        Process.Start(psi)?.Dispose();
    }

    public void OpenUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Only HTTPS links can be opened.", nameof(url));
        }

        Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }
}

/// <summary>Application identity used by Windows notifications and the taskbar (unpackaged app).</summary>
public static class AppUserModel
{
    public const string Id = "WouterPlanet.Beam";
    private const string KeyPath = @"Software\Classes\AppUserModelId\" + Id;

    public static void Register(string displayName, string? iconPath)
    {
        _ = Native.Win32.SetCurrentProcessExplicitAppUserModelID(Id);
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("DisplayName", displayName);
        if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
        {
            key.SetValue("IconUri", iconPath);
        }
    }

    public static void Unregister() => Registry.CurrentUser.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
}

internal static partial class ShellLink
{
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");

    public static void Create(string path, string target, string arguments, string description, string workingDirectory)
    {
        var type = Type.GetTypeFromCLSID(ClsidShellLink, throwOnError: true)!;
        var obj = Activator.CreateInstance(type)!;
        try
        {
            var link = (IShellLinkW)obj;
            link.SetPath(target);
            link.SetArguments(arguments);
            link.SetDescription(description);
            link.SetWorkingDirectory(workingDirectory);
            link.SetIconLocation(target, 0);
            ((IPersistFile)obj).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(obj);
        }
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath(nint file, int maxPath, nint findData, uint flags);

        void GetIDList(out nint idList);

        void SetIDList(nint idList);

        void GetDescription(nint name, int maxName);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetWorkingDirectory(nint dir, int maxPath);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);

        void GetArguments(nint args, int maxPath);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);

        void GetHotkey(out short hotkey);

        void SetHotkey(short hotkey);

        void GetShowCmd(out int showCmd);

        void SetShowCmd(int showCmd);

        void GetIconLocation(nint iconPath, int maxPath, out int icon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pathRel, uint reserved);

        void Resolve(nint hwnd, uint flags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);

        [PreserveSig]
        int IsDirty();

        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);

        void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);

        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
    }
}
