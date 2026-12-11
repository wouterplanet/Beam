using System.Runtime.InteropServices;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Beam.Infrastructure.Hotkeys;

/// <summary>
/// Global hotkeys via RegisterHotKey on a dedicated message-loop thread (thread hotkeys, no window).
/// Registration failures are reported per action so the UI can show conflict guidance (CAP-04).
/// </summary>
public sealed class Win32HotkeyService : IHotkeyService
{
    private const int ProbeId = 0xBEEF;
    private readonly ILogger<Win32HotkeyService> _logger;
    private readonly MessageLoopThread _thread;
    private readonly Dictionary<int, (HotkeyAction Action, HotkeyGesture Gesture)> _registered = [];

    public Win32HotkeyService(ILogger<Win32HotkeyService> logger)
    {
        _logger = logger;
        _thread = new MessageLoopThread("Beam hotkeys");
        _thread.ThreadMessage += OnThreadMessage;
    }

    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    /// <summary>
    /// True when Windows is configured to open Snipping Tool with PrtScn
    /// (HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled; Windows 11 defaults to on when absent).
    /// </summary>
    public static bool? IsPrintScreenReservedBySnipping()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
            return key?.GetValue("PrintScreenKeyForSnippingEnabled") is int v ? v != 0 : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public IReadOnlyList<HotkeyRegistrationResult> RegisterAll(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> gestures)
    {
        ArgumentNullException.ThrowIfNull(gestures);
        return _thread.Invoke(() =>
        {
            UnregisterAllOnThread();
            var results = new List<HotkeyRegistrationResult>();
            foreach (var (action, gesture) in gestures)
            {
                if (!gesture.IsValid)
                {
                    results.Add(new HotkeyRegistrationResult(action, gesture, HotkeyRegistrationStatus.Invalid));
                    continue;
                }

                var id = (int)action + 1;
                if (Win32.RegisterHotKey(0, id, ToNativeModifiers(gesture.Modifiers) | Win32.MOD_NOREPEAT, (uint)gesture.VirtualKey))
                {
                    _registered[id] = (action, gesture);
                    results.Add(new HotkeyRegistrationResult(action, gesture, HotkeyRegistrationStatus.Registered));
                }
                else
                {
                    var error = Marshal.GetLastPInvokeError();
                    _logger.LogWarning("Hotkey {Gesture} for {Action} could not be registered (error {Error})", gesture, action, error);
                    results.Add(new HotkeyRegistrationResult(action, gesture, error == Win32.ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyRegistrationStatus.Conflict : HotkeyRegistrationStatus.Invalid));
                }
            }

            return (IReadOnlyList<HotkeyRegistrationResult>)results;
        });
    }

    public void UnregisterAll() => _thread.Invoke(() =>
    {
        UnregisterAllOnThread();
        return true;
    });

    public HotkeyRegistrationStatus Probe(HotkeyGesture gesture)
    {
        if (!gesture.IsValid)
        {
            return HotkeyRegistrationStatus.Invalid;
        }

        return _thread.Invoke(() =>
        {
            // Gestures Beam already holds are available to Beam.
            if (_registered.Values.Any(r => r.Gesture == gesture))
            {
                return HotkeyRegistrationStatus.Registered;
            }

            if (Win32.RegisterHotKey(0, ProbeId, ToNativeModifiers(gesture.Modifiers) | Win32.MOD_NOREPEAT, (uint)gesture.VirtualKey))
            {
                Win32.UnregisterHotKey(0, ProbeId);
                return HotkeyRegistrationStatus.Registered;
            }

            return Marshal.GetLastPInvokeError() == Win32.ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyRegistrationStatus.Conflict : HotkeyRegistrationStatus.Invalid;
        });
    }

    public void Dispose()
    {
        try
        {
            UnregisterAll();
        }
        catch (InvalidOperationException)
        {
        }

        _thread.Dispose();
    }

    internal static uint ToNativeModifiers(HotkeyModifiers modifiers)
    {
        uint m = 0;
        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            m |= 0x1;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            m |= 0x2;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            m |= 0x4;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            m |= 0x8;
        }

        return m;
    }

    private void UnregisterAllOnThread()
    {
        foreach (var id in _registered.Keys)
        {
            Win32.UnregisterHotKey(0, id);
        }

        _registered.Clear();
    }

    private void OnThreadMessage(MSG msg)
    {
        if (msg.Message == Win32.WM_HOTKEY && _registered.TryGetValue((int)msg.WParam, out var entry))
        {
            try
            {
                HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs(entry.Action));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Hotkey handler failed");
            }
        }
    }
}
