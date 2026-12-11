using Beam.Core.Settings;
using Beam.Core.Tests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Core.Tests.Settings;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("PrintScreen", "PrintScreen")]
    [InlineData("prtsc", "PrintScreen")]
    [InlineData(" shift + ctrl + prtsc ", "Ctrl+Shift+PrintScreen")]
    [InlineData("Win+Alt+Control+Shift+F5", "Ctrl+Alt+Shift+Win+F5")]
    [InlineData("windows+numpad7", "Win+NumPad7")]
    [InlineData("F13", "F13")]
    [InlineData("F24", "F24")]
    [InlineData("Pause", "Pause")]
    [InlineData("ScrollLock", "ScrollLock")]
    [InlineData("Ctrl+Ctrl+a", "Ctrl+A")]
    public void TryParse_NormalizesAndRoundTrips(string text, string expected)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(expected, gesture.ToString());
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var again));
        Assert.Equal(gesture, again);
    }

    [Fact]
    public void TryParse_ProducesVirtualKeyAndModifiers()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+Z", out var gesture));

        Assert.Equal(new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, 'Z'), gesture);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Banana")]
    [InlineData("A")]
    [InlineData("F12")]
    [InlineData("Space")]
    [InlineData("+")]
    public void TryParse_RejectsInvalidGestures(string? text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void ToString_UsesHexForUnknownKeys()
    {
        var gesture = new HotkeyGesture(HotkeyModifiers.Shift, 0xBA);

        Assert.Equal("Shift+0xBA", gesture.ToString());
        Assert.False(gesture.IsValid);
    }

    [Fact]
    public void ConflictDetector_ReportsEachDuplicateAgainstFirstOwner()
    {
        var shared = new HotkeyGesture(HotkeyModifiers.Control, 'Q');
        var gestures = new Dictionary<HotkeyAction, HotkeyGesture>
        {
            [HotkeyAction.CaptureElement] = shared,
            [HotkeyAction.CaptureWindow] = shared,
            [HotkeyAction.CaptureRegion] = new(HotkeyModifiers.None, HotkeyGesture.VkPrintScreen),
            [HotkeyAction.CaptureMonitor] = shared,
        };

        var conflicts = HotkeyConflictDetector.FindInternalConflicts(gestures);

        Assert.Equal(
            new[]
            {
                new HotkeyConflict(HotkeyAction.CaptureWindow, HotkeyAction.CaptureMonitor, shared),
                new HotkeyConflict(HotkeyAction.CaptureWindow, HotkeyAction.CaptureElement, shared),
            },
            conflicts);
    }

    [Fact]
    public void ConflictDetector_DefaultsHaveNoConflicts()
    {
        Assert.Empty(HotkeyConflictDetector.FindInternalConflicts(new HotkeySettings().ToGestures()));
    }
}

public class SettingsValidatorTests
{
    private static IEnumerable<string> Codes(SettingsValidationResult result) => result.Errors.Select(e => e.Code);

    [Fact]
    public void Defaults_AreValid()
    {
        var result = SettingsValidator.Validate(new BeamSettings());

        Assert.True(result.IsValid);
        Assert.Equal(new BeamSettings(), result.Normalized);
    }

    [Fact]
    public void InvalidHotkey_ReportsAction()
    {
        var settings = new BeamSettings { Hotkeys = new HotkeySettings { CaptureFreeform = "Ctrl+Nope" } };

        var error = Assert.Single(SettingsValidator.Validate(settings).Errors);

        Assert.Equal(new SettingsError(SettingsValidator.HotkeyInvalid, nameof(HotkeyAction.CaptureFreeform)), error);
    }

    [Fact]
    public void DuplicateHotkeys_AreReportedCaseInsensitively()
    {
        var settings = new BeamSettings { Hotkeys = new HotkeySettings { CaptureMonitor = "alt+prtsc" } };

        var error = Assert.Single(SettingsValidator.Validate(settings).Errors);

        Assert.Equal(new SettingsError(SettingsValidator.HotkeyDuplicate, "CaptureWindow/CaptureMonitor"), error);
    }

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("ftp://example.com/x")]
    [InlineData("example.com")]
    public void NonHttpsUrls_AreRejectedForEveryUrlSetting(string url)
    {
        var settings = new BeamSettings
        {
            Cloud = new CloudSettings { GatewayUrl = url, R2PublicBaseUrl = url },
            Privacy = new PrivacySettings { CrashReportEndpoint = url },
        };

        var result = SettingsValidator.Validate(settings);

        Assert.Equal(3, result.Errors.Count);
        Assert.All(result.Errors, e => Assert.Equal(new SettingsError(SettingsValidator.UrlNotHttps, url), e));
    }

    [Theory]
    [InlineData(@"relative\folder")]
    [InlineData(@"C:folder")]
    [InlineData(@"\rooted\but\no\drive")]
    public void SaveFolder_MustBeFullyQualified(string folder)
    {
        var result = SettingsValidator.Validate(new BeamSettings { SaveFolder = folder });

        Assert.Equal(new SettingsError(SettingsValidator.SaveFolderInvalid, folder), Assert.Single(result.Errors));
    }

    [Fact]
    public void SaveFolder_AcceptsAbsolutePath()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Beam");

        Assert.True(SettingsValidator.Validate(new BeamSettings { SaveFolder = folder }).IsValid);
    }

    [Theory]
    [InlineData(@"C:\bad<>|name")]
    [InlineData(@"C:\Pictures\what?")]
    [InlineData(@"C:\Pictures\*")]
    [InlineData(@"C:\Pictures\say ""hi""")]
    [InlineData(@"C:\Pictures\stream:name")]
    [InlineData("C:\\Pictures\\tab\there")]
    [InlineData(@"\\server\share\bad|name")]
    public void SaveFolder_WithCharactersWindowsRejects_IsInvalid(string folder)
    {
        var result = SettingsValidator.Validate(new BeamSettings { SaveFolder = folder });

        Assert.Equal(new SettingsError(SettingsValidator.SaveFolderInvalidCharacters, folder), Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData(@"\\server\share\Beam shots")]
    [InlineData(@"\\?\C:\Users\you\Pictures\Beam")]
    [InlineData(@"D:\Screens (2026) & more\#1")]
    public void SaveFolder_RootsAndUnusualButValidNames_AreAccepted(string folder)
    {
        Assert.True(SettingsValidator.Validate(new BeamSettings { SaveFolder = folder }).IsValid);
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#GG0000")]
    [InlineData("")]
    public void WatermarkColor_MustParse(string color)
    {
        var result = SettingsValidator.Validate(new BeamSettings { Watermark = new WatermarkSettings { Color = color } });

        Assert.Equal(new[] { SettingsValidator.WatermarkColorInvalid }, Codes(result));
    }

    [Fact]
    public void MultipleProblems_AreAllReported()
    {
        var settings = new BeamSettings
        {
            SaveFolder = "relative",
            Watermark = new WatermarkSettings { Color = "nope" },
            Hotkeys = new HotkeySettings { CaptureElement = "Q" },
            Cloud = new CloudSettings { GatewayUrl = "http://gateway" },
        };

        var codes = Codes(SettingsValidator.Validate(settings)).Order(StringComparer.Ordinal);

        Assert.Equal(
            new[] { SettingsValidator.HotkeyInvalid, SettingsValidator.SaveFolderInvalid, SettingsValidator.UrlNotHttps, SettingsValidator.WatermarkColorInvalid },
            codes);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(9, 10)]
    [InlineData(10, 10)]
    [InlineData(750, 750)]
    [InlineData(10_000, 10_000)]
    [InlineData(10_001, 10_000)]
    [InlineData(int.MaxValue, 10_000)]
    public void HistoryMaxCount_IsClamped(int value, int expected)
    {
        var result = SettingsValidator.Validate(new BeamSettings { HistoryMaxCount = value });

        Assert.True(result.IsValid);
        Assert.Equal(expected, result.Normalized.HistoryMaxCount);
    }

    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(5, 5)]
    [InlineData(7, 7)]
    [InlineData(8, 7)]
    [InlineData(365, 7)]
    public void PresignedExpiry_IsClampedToSevenDays(int value, int expected)
    {
        var result = SettingsValidator.Validate(new BeamSettings { Cloud = new CloudSettings { R2PresignedExpiryDays = value } });

        Assert.Equal(expected, result.Normalized.Cloud.R2PresignedExpiryDays);
    }

    [Fact]
    public void Normalization_ClampsAndTrimsValues()
    {
        var settings = new BeamSettings
        {
            SchemaVersion = 0,
            Watermark = new WatermarkSettings { FontSize = double.NaN, Opacity = 5, Text = new string('w', 250) },
            Cloud = new CloudSettings
            {
                ClientUploadsPerMinute = 1000,
                R2AccountId = "  acct  ",
                R2Bucket = " bucket ",
                R2AccessKeyId = "\tkey\n",
                R2PublicBaseUrl = " https://img.example.com/// ",
                GatewayUrl = "https://gw.example.com/",
            },
        };

        var result = SettingsValidator.Validate(settings);
        var n = result.Normalized;

        Assert.True(result.IsValid);
        Assert.Equal(BeamSettings.CurrentSchemaVersion, n.SchemaVersion);
        Assert.Equal(24, n.Watermark.FontSize);
        Assert.Equal(1, n.Watermark.Opacity);
        Assert.Equal(200, n.Watermark.Text.Length);
        Assert.Equal(60, n.Cloud.ClientUploadsPerMinute);
        Assert.Equal("acct", n.Cloud.R2AccountId);
        Assert.Equal("bucket", n.Cloud.R2Bucket);
        Assert.Equal("key", n.Cloud.R2AccessKeyId);
        Assert.Equal("https://img.example.com", n.Cloud.R2PublicBaseUrl);
        Assert.Equal("https://gw.example.com", n.Cloud.GatewayUrl);
    }

    [Theory]
    [InlineData(1.0, 8.0)]
    [InlineData(500.0, 200.0)]
    [InlineData(double.PositiveInfinity, 24.0)]
    public void WatermarkFontSize_IsClamped(double value, double expected)
    {
        var result = SettingsValidator.Validate(new BeamSettings { Watermark = new WatermarkSettings { FontSize = value } });

        Assert.Equal(expected, result.Normalized.Watermark.FontSize);
    }

    [Theory]
    [InlineData(0.0, 0.05)]
    [InlineData(-1.0, 0.05)]
    [InlineData(double.NaN, 0.6)]
    public void WatermarkOpacity_IsClamped(double value, double expected)
    {
        var result = SettingsValidator.Validate(new BeamSettings { Watermark = new WatermarkSettings { Opacity = value } });

        Assert.Equal(expected, result.Normalized.Watermark.Opacity);
    }
}

public class SettingsServiceTests
{
    [Fact]
    public void Constructor_NormalizesLoadedSettings()
    {
        var store = new InMemorySettingsStore(new BeamSettings { HistoryMaxCount = 1, Cloud = new CloudSettings { R2PresignedExpiryDays = 30 } });

        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance);

        Assert.Equal(10, service.Current.HistoryMaxCount);
        Assert.Equal(7, service.Current.Cloud.R2PresignedExpiryDays);
    }

    [Fact]
    public async Task Update_AppliesImmediatelyRaisesChangedAndSaves()
    {
        var store = new InMemorySettingsStore();
        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance);
        var events = new List<SettingsChangedEventArgs>();
        service.Changed += (_, e) => events.Add(e);

        var errors = service.Update(s => s with { HistoryMaxCount = 20_000, ShowNotifications = false });

        Assert.Empty(errors);
        Assert.Equal(10_000, service.Current.HistoryMaxCount);
        var change = Assert.Single(events);
        Assert.Equal(500, change.Previous.HistoryMaxCount);
        Assert.Same(service.Current, change.Current);

        await service.FlushAsync();
        Assert.Equal(service.Current, store.LastSaved);
    }

    [Fact]
    public async Task Update_RejectsInvalidChangeWithoutSideEffects()
    {
        var store = new InMemorySettingsStore();
        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance);
        var before = service.Current;
        var raised = false;
        service.Changed += (_, _) => raised = true;

        var errors = service.Update(s => s with { SaveFolder = "relative", HistoryMaxCount = 42 });

        Assert.Equal(SettingsValidator.SaveFolderInvalid, Assert.Single(errors).Code);
        Assert.Same(before, service.Current);
        Assert.False(raised);
        await service.FlushAsync();
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task Update_NoOpDoesNotRaiseOrSave()
    {
        var store = new InMemorySettingsStore();
        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance);
        var raised = false;
        service.Changed += (_, _) => raised = true;

        Assert.Empty(service.Update(s => s with { Hotkeys = new HotkeySettings() }));

        Assert.False(raised);
        await service.FlushAsync();
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task RapidUpdates_AreCoalescedIntoLatestSave()
    {
        var store = new InMemorySettingsStore();
        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance) { SaveDelay = TimeSpan.FromSeconds(30) };

        for (var i = 0; i < 5; i++)
        {
            service.Update(s => s with { HistoryMaxCount = 100 + i });
        }

        await service.FlushAsync();

        Assert.Equal(104, Assert.Single(store.Saved).HistoryMaxCount);
    }

    [Fact]
    public async Task DelayedSave_HappensWithoutFlush()
    {
        var store = new InMemorySettingsStore();
        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance) { SaveDelay = TimeSpan.Zero };

        service.Update(s => s with { Theme = ThemePreference.Dark });

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (store.LastSaved is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(ThemePreference.Dark, store.LastSaved?.Theme);
    }

    [Fact]
    public async Task ResetToDefaults_RestoresDefaultsAndNotifies()
    {
        var store = new InMemorySettingsStore(new BeamSettings { Theme = ThemePreference.Light, HistoryMaxCount = 50 });
        using var service = new SettingsService(store, NullLogger<SettingsService>.Instance);
        SettingsChangedEventArgs? change = null;
        service.Changed += (_, e) => change = e;

        service.ResetToDefaults();
        await service.FlushAsync();

        Assert.Equal(new BeamSettings(), service.Current);
        Assert.Equal(ThemePreference.Light, change?.Previous.Theme);
        Assert.Equal(new BeamSettings(), store.LastSaved);
    }
}
