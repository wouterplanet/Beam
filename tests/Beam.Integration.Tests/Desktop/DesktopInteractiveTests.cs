using System.Buffers.Binary;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Capture;
using Beam.Infrastructure.Clipboard;
using Beam.Infrastructure.Hotkeys;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Desktop;

/// <summary>Writes to the real Windows clipboard (overwrites its current contents). Requires a logged-on desktop session.</summary>
[Trait("Category", "Interactive")]
[Collection(SharedUserStateCollection.Name)]
public sealed class Win32ClipboardServiceTests : IDisposable
{
    private readonly Win32ClipboardService _clipboard = new(NullLogger<Win32ClipboardService>.Instance);

    public void Dispose() => _clipboard.Dispose();

    private static PixelBuffer TestImage()
    {
        var image = new PixelBuffer(7, 5);
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                image.SetPixel(x, y, 0xFF000000 | ((uint)(x * 30) << 16) | ((uint)(y * 50) << 8) | 0x40);
            }
        }

        image.SetPixel(0, 0, 0xFFFF0000);
        image.SetPixel(1, 0, 0x00123456);
        image.SetPixel(2, 0, 0x80000000);
        return image;
    }

    [Fact]
    public async Task SetImage_PublishesPngDibV5AndDibInOneTransaction()
    {
        var image = TestImage();
        var png = PngCodec.Encode(image);

        await _clipboard.SetImageAsync(image, png);

        var clipPng = NativeTestMethods.ReadClipboard(NativeTestMethods.PngFormat);
        Assert.NotNull(clipPng);
        Assert.True(clipPng.Length >= png.Length);
        Assert.Equal(png, clipPng[..png.Length]);
        Assert.Equal(image.Data, PngCodec.Decode(clipPng.AsSpan(0, png.Length)).Data);

        var v5 = NativeTestMethods.ReadClipboard(NativeTestMethods.CfDibV5);
        Assert.NotNull(v5);
        Assert.Equal(124u, BinaryPrimitives.ReadUInt32LittleEndian(v5));
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(v5.AsSpan(4)));
        Assert.Equal(5, BinaryPrimitives.ReadInt32LittleEndian(v5.AsSpan(8)));
        Assert.Equal(32, BinaryPrimitives.ReadUInt16LittleEndian(v5.AsSpan(14)));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(v5.AsSpan(16)));
        Assert.Equal(0xFF000000u, BinaryPrimitives.ReadUInt32LittleEndian(v5.AsSpan(52)));
        for (var y = 0; y < image.Height; y++)
        {
            // Bottom-up rows with straight (unpremultiplied) alpha, so transparency survives paste.
            var row = v5.AsSpan(124 + ((image.Height - 1 - y) * image.Stride), image.Stride).ToArray();
            Assert.Equal(image.Row(y).ToArray(), row);
        }

        var dib = NativeTestMethods.ReadClipboard(NativeTestMethods.CfDib);
        Assert.NotNull(dib);
        Assert.Equal(40u, BinaryPrimitives.ReadUInt32LittleEndian(dib));
        var top = 40 + ((image.Height - 1) * image.Stride);
        uint DibPixel(int x) => BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(top + (x * 4)));
        Assert.Equal(0xFFFF0000u, DibPixel(0));
        Assert.Equal(0xFFFFFFFFu, DibPixel(1));
        var halfBlackOnWhite = DibPixel(2);
        Assert.Equal(0xFFu, halfBlackOnWhite >> 24);
        Assert.InRange(halfBlackOnWhite & 0xFF, 126u, 128u);
    }

    [Fact]
    public async Task SetText_PublishesUnicodeText()
    {
        const string text = "https://cdn.example.com/i/abc.png ✓ ünïcödé";

        await _clipboard.SetTextAsync(text);

        Assert.Equal(text, NativeTestMethods.ReadClipboardText());
        Assert.Null(NativeTestMethods.ReadClipboard(NativeTestMethods.PngFormat));
    }

    [Fact]
    public async Task SetImage_ReplacesPreviousText()
    {
        await _clipboard.SetTextAsync("old");
        var image = TestImage();

        await _clipboard.SetImageAsync(image, PngCodec.Encode(image));

        Assert.NotNull(NativeTestMethods.ReadClipboard(NativeTestMethods.PngFormat));
        Assert.Null(NativeTestMethods.ReadClipboardText());
    }
}

/// <summary>Captures the real desktop. Requires an unlocked interactive session.</summary>
[Trait("Category", "Interactive")]
public sealed class GdiScreenCaptureServiceTests
{
    [InputDesktopFact]
    public void CaptureDesktop_ReturnsOpaqueVirtualDesktopWithMonitorLayout()
    {
        var clock = new FakeClock(new DateTimeOffset(2024, 5, 1, 12, 0, 0, TimeSpan.Zero));

        var snapshot = new GdiScreenCaptureService(clock, NullLogger<GdiScreenCaptureService>.Instance).CaptureDesktop();

        Assert.Equal("gdi", snapshot.Source);
        Assert.Equal(clock.Now, snapshot.CapturedAt);
        Assert.True(snapshot.VirtualBounds.Width > 0 && snapshot.VirtualBounds.Height > 0);
        Assert.Equal(snapshot.VirtualBounds.Width, snapshot.Image.Width);
        Assert.Equal(snapshot.VirtualBounds.Height, snapshot.Image.Height);
        Assert.NotEmpty(snapshot.Monitors);
        Assert.Single(snapshot.Monitors, m => m.IsPrimary);
        Assert.All(snapshot.Monitors, m =>
        {
            Assert.Equal(m.Bounds, snapshot.VirtualBounds.Intersect(m.Bounds));
            Assert.True(m.Scale > 0);
        });

        var data = snapshot.Image.Data;
        var distinct = new HashSet<uint>();
        for (var i = 0; i < data.Length; i += 4)
        {
            Assert.Equal(255, data[i + 3]);
            if (distinct.Count < 2)
            {
                distinct.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i)));
            }
        }

        Assert.Equal(2, distinct.Count);
    }

    [InputDesktopFact]
    public void CaptureRect_ReturnsRequestedSizeFullyOpaque()
    {
        var image = GdiScreenCaptureService.CaptureRect(0, 0, 33, 17);

        Assert.Equal(33, image.Width);
        Assert.Equal(17, image.Height);
        Assert.All(Enumerable.Range(0, 33 * 17), i => Assert.Equal(255, image.Data[(i * 4) + 3]));
    }
}

/// <summary>Registers real global hotkeys and injects a key chord. Requires an interactive desktop.</summary>
[Trait("Category", "Interactive")]
[Collection(SharedUserStateCollection.Name)]
public sealed class Win32HotkeyServiceTests
{
    private const int VkF24 = 0x87;
    private const ushort VkShift = 0x10;
    private const ushort VkControl = 0x11;
    private static readonly HotkeyGesture Gesture = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, VkF24);

    [Fact]
    public void ProbeRegisterAndConflict_AcrossTwoServices()
    {
        using var first = new Win32HotkeyService(NullLogger<Win32HotkeyService>.Instance);
        using var second = new Win32HotkeyService(NullLogger<Win32HotkeyService>.Instance);

        Assert.Equal(HotkeyRegistrationStatus.Registered, first.Probe(Gesture));

        var results = first.RegisterAll(new Dictionary<HotkeyAction, HotkeyGesture>
        {
            [HotkeyAction.CaptureRegion] = Gesture,
            [HotkeyAction.CaptureWindow] = new HotkeyGesture(HotkeyModifiers.None, 0x41),
        });

        Assert.Equal(HotkeyRegistrationStatus.Registered, Assert.Single(results, r => r.Action == HotkeyAction.CaptureRegion).Status);
        Assert.Equal(HotkeyRegistrationStatus.Invalid, Assert.Single(results, r => r.Action == HotkeyAction.CaptureWindow).Status);
        Assert.Equal(HotkeyRegistrationStatus.Registered, first.Probe(Gesture));
        Assert.Equal(HotkeyRegistrationStatus.Conflict, second.Probe(Gesture));

        var conflict = Assert.Single(second.RegisterAll(new Dictionary<HotkeyAction, HotkeyGesture> { [HotkeyAction.CaptureMonitor] = Gesture }));
        Assert.Equal(HotkeyRegistrationStatus.Conflict, conflict.Status);

        first.UnregisterAll();

        Assert.Equal(HotkeyRegistrationStatus.Registered, second.Probe(Gesture));
    }

    [InputDesktopFact]
    public async Task RegisteredHotkey_RaisesHotkeyPressedForItsAction()
    {
        using var service = new Win32HotkeyService(NullLogger<Win32HotkeyService>.Instance);
        var pressed = new TaskCompletionSource<HotkeyAction>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.HotkeyPressed += (_, e) => pressed.TrySetResult(e.Action);
        var result = Assert.Single(service.RegisterAll(new Dictionary<HotkeyAction, HotkeyGesture> { [HotkeyAction.CaptureFreeform] = Gesture }));
        Assert.Equal(HotkeyRegistrationStatus.Registered, result.Status);

        NativeTestMethods.SendChord(VkF24, VkControl, VkShift);

        Assert.Equal(HotkeyAction.CaptureFreeform, await pressed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Probe_InvalidGesture_IsInvalidWithoutTouchingWindows()
    {
        using var service = new Win32HotkeyService(NullLogger<Win32HotkeyService>.Instance);

        Assert.Equal(HotkeyRegistrationStatus.Invalid, service.Probe(new HotkeyGesture(HotkeyModifiers.Control, 0)));
    }
}

public sealed class HotkeyModifierMappingTests
{
    [Theory]
    [InlineData(HotkeyModifiers.None, 0u)]
    [InlineData(HotkeyModifiers.Alt, 0x1u)]
    [InlineData(HotkeyModifiers.Control, 0x2u)]
    [InlineData(HotkeyModifiers.Shift, 0x4u)]
    [InlineData(HotkeyModifiers.Windows, 0x8u)]
    [InlineData(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Windows, 0xFu)]
    public void ModifiersMapToWin32ModFlags(HotkeyModifiers modifiers, uint expected) =>
        Assert.Equal(expected, Win32HotkeyService.ToNativeModifiers(modifiers));

    [Theory]
    [InlineData("Ctrl+Shift+F24", HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x87)]
    [InlineData("Alt+PrintScreen", HotkeyModifiers.Alt, HotkeyGesture.VkPrintScreen)]
    public void ParsedGestures_ProduceTheExpectedRegistrationArguments(string text, HotkeyModifiers modifiers, int vk)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));

        Assert.Equal(vk, gesture.VirtualKey);
        Assert.Equal(Win32HotkeyService.ToNativeModifiers(modifiers), Win32HotkeyService.ToNativeModifiers(gesture.Modifiers));
    }
}
