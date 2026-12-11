using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Beam.CaptureSpike;

internal sealed class WgcStats
{
    public List<double> FirstFrameLatencyMs { get; } = [];

    public string BorderResult { get; set; } = "not attempted";

    public string CursorResult { get; set; } = "not attempted";
}

/// <summary>D3D11 device shared with Windows.Graphics.Capture through an IDirect3DDevice wrapper.</summary>
internal sealed unsafe class WgcDevice : IDisposable
{
    private static readonly FeatureLevel[] FeatureLevels =
    [
        FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0,
    ];

    private WgcDevice(ID3D11Device device, ID3D11DeviceContext context, IDirect3DDevice winRtDevice, IDXGIAdapter adapter, string driverType)
    {
        Device = device;
        Context = context;
        WinRtDevice = winRtDevice;
        Adapter = adapter;
        AdapterName = $"{adapter.Description.Description} ({driverType})";
    }

    public ID3D11Device Device { get; }

    public ID3D11DeviceContext Context { get; }

    public IDirect3DDevice WinRtDevice { get; }

    public IDXGIAdapter Adapter { get; }

    public string AdapterName { get; }

    public Lock ContextLock { get; } = new();

    public static WgcDevice Create()
    {
        var driverType = "Hardware";
        var result = D3D11.D3D11CreateDevice(0, DriverType.Hardware, DeviceCreationFlags.BgraSupport, FeatureLevels, out ID3D11Device device, out ID3D11DeviceContext context);
        if (result.Failure)
        {
            driverType = "WARP";
            D3D11.D3D11CreateDevice(0, DriverType.Warp, DeviceCreationFlags.BgraSupport, FeatureLevels, out device, out context).CheckError();
        }

        using (var multithread = device.QueryInterfaceOrNull<ID3D11Multithread>())
        {
            multithread?.SetMultithreadProtected(true);
        }

        using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(Native.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var inspectable));
        IDirect3DDevice winRtDevice;
        try
        {
            winRtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            Marshal.Release(inspectable);
        }

        dxgiDevice.GetAdapter(out var adapter).CheckError();
        return new WgcDevice(device, context, winRtDevice, adapter!, driverType);
    }

    public ulong QueryLocalVideoMemory()
    {
        using var adapter3 = Adapter.QueryInterfaceOrNull<IDXGIAdapter3>();
        return adapter3 is null ? 0 : adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local).CurrentUsage;
    }

    public void Dispose()
    {
        WinRtDevice.Dispose();
        Context.ClearState();
        Context.Flush();
        Context.Dispose();
        Device.Dispose();
        Adapter.Dispose();
    }
}

/// <summary>Windows.Graphics.Capture (GraphicsCaptureItem per monitor via IGraphicsCaptureItemInterop::CreateForMonitor).</summary>
internal static unsafe class WgcCapturer
{
    private static readonly Guid IidGraphicsCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidGraphicsCaptureSession3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
    private static readonly Guid IidDirect3DDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid IidD3D11Texture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    public static bool IsSupported() => GraphicsCaptureSession.IsSupported();

    public static bool IsBorderRequiredPresent() =>
        ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired");

    public static bool IsCursorCaptureEnabledPresent() =>
        ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled");

    public static GraphicsCaptureItem CreateItemForMonitor(nint monitor)
    {
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        nint hstring;
        fixed (char* name = className)
        {
            Marshal.ThrowExceptionForHR(Native.WindowsCreateString(name, (uint)className.Length, out hstring));
        }

        nint interop;
        try
        {
            var iid = IidGraphicsCaptureItemInterop;
            Marshal.ThrowExceptionForHR(Native.RoGetActivationFactory(hstring, &iid, out interop));
        }
        finally
        {
            Native.WindowsDeleteString(hstring);
        }

        try
        {
            // IGraphicsCaptureItemInterop : IUnknown { CreateForWindow (slot 3); CreateForMonitor (slot 4); }
            var vtbl = *(void***)interop;
            var createForMonitor = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)vtbl[4];
            var itemIid = IidGraphicsCaptureItem;
            nint item;
            Marshal.ThrowExceptionForHR(createForMonitor(interop, monitor, &itemIid, &item));
            try
            {
                return GraphicsCaptureItem.FromAbi(item);
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    /// <summary>Applies IsCursorCaptureEnabled=false and (Windows 11+) IsBorderRequired=false, recording the outcome.</summary>
    public static void ConfigureSession(GraphicsCaptureSession session, WgcStats stats)
    {
        if (IsCursorCaptureEnabledPresent())
        {
            try
            {
                session.IsCursorCaptureEnabled = false;
                stats.CursorResult = $"IsCursorCaptureEnabled=false ok (read back {session.IsCursorCaptureEnabled})";
            }
            catch (Exception ex)
            {
                stats.CursorResult = $"IsCursorCaptureEnabled=false failed: {ex.GetType().Name} 0x{ex.HResult:X8}";
            }
        }
        else
        {
            stats.CursorResult = "IsCursorCaptureEnabled not present";
        }

        if (!IsBorderRequiredPresent())
        {
            stats.BorderResult = "IsBorderRequired not present in OS metadata (ApiInformation) — not attempted";
            return;
        }

        // IsBorderRequired is not in the 10.0.19041 projection, so call IGraphicsCaptureSession3 through its vtable:
        // IInspectable (slots 0-5), get_IsBorderRequired (6), put_IsBorderRequired (7).
        var session3 = QueryInterface(((IWinRTObject)session).NativeObject.ThisPtr, IidGraphicsCaptureSession3);
        if (session3 == 0)
        {
            stats.BorderResult = "QueryInterface(IGraphicsCaptureSession3) failed";
            return;
        }

        try
        {
            var vtbl = *(void***)session3;
            var put = (delegate* unmanaged[Stdcall]<nint, byte, int>)vtbl[7];
            var get = (delegate* unmanaged[Stdcall]<nint, byte*, int>)vtbl[6];
            var hrPut = put(session3, 0);
            byte value = 255;
            var hrGet = get(session3, &value);
            stats.BorderResult = $"put_IsBorderRequired(false) hr=0x{hrPut:X8}; get hr=0x{hrGet:X8} value={value}";
        }
        finally
        {
            Marshal.Release(session3);
        }
    }

    /// <summary>
    /// Cold capture: (optionally) create the D3D device, then per monitor create item + frame pool + session,
    /// start, wait for the first frame, copy it to the CPU, and tear everything down.
    /// </summary>
    public static CaptureFrame CaptureCold(string method, RECT bounds, IReadOnlyList<MonitorDescription> monitors, WgcDevice? sharedDevice, PhaseTimer? phases, WgcStats stats, TimeSpan firstFrameTimeout)
    {
        phases?.Begin();
        var ownDevice = sharedDevice is null ? WgcDevice.Create() : null;
        var device = sharedDevice ?? ownDevice!;
        if (ownDevice is not null)
        {
            phases?.Mark("D3D11 device + IDirect3DDevice");
        }

        try
        {
            var frame = new CaptureFrame(method, bounds);
            foreach (var monitor in monitors)
            {
                CaptureMonitorCold(device, monitor, frame, phases, stats, firstFrameTimeout);
            }

            return frame;
        }
        finally
        {
            ownDevice?.Dispose();
        }
    }

    public static ID3D11Texture2D GetTexture(IDirect3DSurface surface)
    {
        var access = QueryInterface(((IWinRTObject)surface).NativeObject.ThisPtr, IidDirect3DDxgiInterfaceAccess);
        if (access == 0)
        {
            throw new InvalidOperationException("QueryInterface(IDirect3DDxgiInterfaceAccess) failed.");
        }

        try
        {
            // IDirect3DDxgiInterfaceAccess : IUnknown { GetInterface (slot 3) }
            var vtbl = *(void***)access;
            var getInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[3];
            var iid = IidD3D11Texture2D;
            nint texture;
            Marshal.ThrowExceptionForHR(getInterface(access, &iid, &texture));
            return new ID3D11Texture2D(texture);
        }
        finally
        {
            Marshal.Release(access);
        }
    }

    public static ID3D11Texture2D CreateLike(ID3D11Device device, Texture2DDescription source, bool staging) =>
        device.CreateTexture2D(new Texture2DDescription
        {
            Width = source.Width,
            Height = source.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = source.Format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = staging ? ResourceUsage.Staging : ResourceUsage.Default,
            BindFlags = BindFlags.None,
            CPUAccessFlags = staging ? CpuAccessFlags.Read : CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None,
        });

    public static void ReadBack(WgcDevice device, ID3D11Texture2D staging, RECT monitorBounds, CaptureFrame frame)
    {
        var desc = staging.Description;
        var mapped = device.Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var w = Math.Min((int)desc.Width, monitorBounds.Width);
            var h = Math.Min((int)desc.Height, monitorBounds.Height);
            frame.Blit(mapped.DataPointer, (int)mapped.RowPitch, w, h, monitorBounds.Left, monitorBounds.Top);
        }
        finally
        {
            device.Context.Unmap(staging, 0);
        }
    }

    private static void CaptureMonitorCold(WgcDevice device, MonitorDescription monitor, CaptureFrame frame, PhaseTimer? phases, WgcStats stats, TimeSpan firstFrameTimeout)
    {
        // Declared first so it is disposed last (after the pool can no longer raise FrameArrived).
        using var arrived = new ManualResetEventSlim(false);
        var item = CreateItemForMonitor(monitor.Handle);
        phases?.Mark("CreateForMonitor");
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device.WinRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        ConfigureSession(session, stats);
        pool.FrameArrived += (_, _) => arrived.Set();
        phases?.Mark("FramePool+Session");

        var start = Stopwatch.GetTimestamp();
        session.StartCapture();
        if (!arrived.Wait(firstFrameTimeout))
        {
            throw new TimeoutException($"WGC: no frame within {firstFrameTimeout.TotalMilliseconds} ms for {monitor.DeviceName}.");
        }

        stats.FirstFrameLatencyMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        phases?.Mark("StartCapture->FrameArrived");

        using var captured = pool.TryGetNextFrame() ?? throw new InvalidOperationException("TryGetNextFrame returned null after FrameArrived.");
        using var texture = GetTexture(captured.Surface);
        using var staging = CreateLike(device.Device, texture.Description, staging: true);
        lock (device.ContextLock)
        {
            device.Context.CopyResource(staging, texture);
            ReadBack(device, staging, monitor.Bounds, frame);
        }

        phases?.Mark("copy+map+readback");
    }

    private static nint QueryInterface(nint unknown, Guid iid)
    {
        // IUnknown::QueryInterface is vtable slot 0.
        var vtbl = *(void***)unknown;
        var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];
        nint result;
        return qi(unknown, &iid, &result) >= 0 ? result : 0;
    }
}

/// <summary>
/// "Warm" WGC: one session per monitor kept alive; every FrameArrived is copied into a GPU cache texture,
/// so a capture only needs cache -> staging -> CPU. This is continuous capture while the desktop changes.
/// </summary>
internal sealed class WgcWarmSession : IDisposable
{
    private readonly WgcDevice _device;
    private readonly List<MonitorSession> _sessions = [];
    private int _frames;
    private long _lastArrival;

    public WgcWarmSession(WgcDevice device, IReadOnlyList<MonitorDescription> monitors, WgcStats stats)
    {
        _device = device;
        try
        {
            foreach (var monitor in monitors)
            {
                var item = WgcCapturer.CreateItemForMonitor(monitor.Handle);
                var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device.WinRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
                var session = pool.CreateCaptureSession(item);
                WgcCapturer.ConfigureSession(session, stats);
                var ms = new MonitorSession(monitor, pool, session);
                pool.FrameArrived += (sender, _) => OnFrameArrived(ms, sender);
                _sessions.Add(ms);
                session.StartCapture();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int FrameCount => Volatile.Read(ref _frames);

    public long LastArrivalTimestamp => Interlocked.Read(ref _lastArrival);

    public int Errors { get; private set; }

    public bool WaitForFrames(int greaterThan, TimeSpan timeout)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (FrameCount <= greaterThan || !_sessions.TrueForAll(s => s.Cache is not null))
        {
            if (Stopwatch.GetTimestamp() > deadline)
            {
                return false;
            }

            Thread.Sleep(1);
        }

        return true;
    }

    public CaptureFrame Capture(string method, RECT bounds)
    {
        var frame = new CaptureFrame(method, bounds);
        lock (_device.ContextLock)
        {
            foreach (var s in _sessions)
            {
                if (s.Cache is null || s.Staging is null)
                {
                    throw new InvalidOperationException("WGC warm session has no cached frame yet.");
                }

                _device.Context.CopyResource(s.Staging, s.Cache);
                WgcCapturer.ReadBack(_device, s.Staging, s.Monitor.Bounds, frame);
            }
        }

        return frame;
    }

    public void Dispose()
    {
        foreach (var s in _sessions)
        {
            s.Session.Dispose();
            s.Pool.Dispose();
            lock (_device.ContextLock)
            {
                s.Cache?.Dispose();
                s.Staging?.Dispose();
                s.Cache = null;
                s.Staging = null;
            }
        }

        _sessions.Clear();
    }

    private void OnFrameArrived(MonitorSession ms, Direct3D11CaptureFramePool pool)
    {
        try
        {
            using var captured = pool.TryGetNextFrame();
            if (captured is null)
            {
                return;
            }

            using var texture = WgcCapturer.GetTexture(captured.Surface);
            lock (_device.ContextLock)
            {
                var desc = texture.Description;
                if (ms.Cache is null || ms.Cache.Description.Width != desc.Width || ms.Cache.Description.Height != desc.Height)
                {
                    ms.Cache?.Dispose();
                    ms.Staging?.Dispose();
                    ms.Cache = WgcCapturer.CreateLike(_device.Device, desc, staging: false);
                    ms.Staging = WgcCapturer.CreateLike(_device.Device, desc, staging: true);
                }

                _device.Context.CopyResource(ms.Cache, texture);
            }

            Interlocked.Exchange(ref _lastArrival, Stopwatch.GetTimestamp());
            Interlocked.Increment(ref _frames);
        }
#pragma warning disable CA1031 // Never let an exception escape a WinRT callback thread in a measurement tool.
        catch (Exception)
#pragma warning restore CA1031
        {
            Errors++;
        }
    }

    private sealed class MonitorSession(MonitorDescription monitor, Direct3D11CaptureFramePool pool, GraphicsCaptureSession session)
    {
        public MonitorDescription Monitor { get; } = monitor;

        public Direct3D11CaptureFramePool Pool { get; } = pool;

        public GraphicsCaptureSession Session { get; } = session;

        public ID3D11Texture2D? Cache { get; set; }

        public ID3D11Texture2D? Staging { get; set; }
    }
}
