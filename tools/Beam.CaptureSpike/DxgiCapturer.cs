using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Beam.CaptureSpike;

internal sealed record DxgiOutputDescription(
    int AdapterIndex,
    string AdapterName,
    uint VendorId,
    uint DeviceId,
    bool SoftwareAdapter,
    int OutputIndex,
    string DeviceName,
    RECT Desktop,
    bool AttachedToDesktop,
    string Rotation);

/// <summary>Per-capture DXGI statistics.</summary>
internal sealed class DxgiFrameStats
{
    public int FramesAcquired { get; set; }

    public int CacheHits { get; set; }

    public int FirstFramesWithZeroPresentTime { get; set; }

    public int ProtectedContentMaskedOut { get; set; }

    public int AccessLost { get; set; }

    public int RotatedOutputs { get; set; }

    /// <summary>Frames with LastPresentTime=0 that were released because a real desktop image was required.</summary>
    public int EmptyFramesSkipped { get; set; }

    public int FirstImageTimeouts { get; set; }
}

/// <summary>
/// DXGI Desktop Duplication (IDXGIOutput1::DuplicateOutput) of every attached output.
/// Can be used "cold" (create, capture once, dispose) or "warm" (kept alive, last frame cached on the GPU).
/// </summary>
internal sealed class DxgiDuplicator : IDisposable
{
    public const int DxgiErrorNotFound = unchecked((int)0x887A0002);
    public const int DxgiErrorAccessLost = unchecked((int)0x887A0026);
    public const int DxgiErrorWaitTimeout = unchecked((int)0x887A0027);

    private static readonly FeatureLevel[] FeatureLevels =
    [
        FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0,
    ];

    private readonly List<AdapterState> _adapters = [];
    private readonly bool _keepCache;

    private DxgiDuplicator(bool keepCache) => _keepCache = keepCache;

    public static List<DxgiOutputDescription> Enumerate()
    {
        var result = new List<DxgiOutputDescription>();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
        {
            using (adapter)
            {
                var ad = adapter.Description1;
                for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                {
                    using (output)
                    {
                        var od = output.Description;
                        result.Add(new DxgiOutputDescription(
                            (int)a,
                            ad.Description,
                            ad.VendorId,
                            ad.DeviceId,
                            (ad.Flags & AdapterFlags.Software) != 0,
                            (int)o,
                            od.DeviceName,
                            new RECT(od.DesktopCoordinates.Left, od.DesktopCoordinates.Top, od.DesktopCoordinates.Right, od.DesktopCoordinates.Bottom),
                            od.AttachedToDesktop,
                            od.Rotation.ToString()));
                    }
                }

                if (result.All(r => r.AdapterIndex != (int)a))
                {
                    result.Add(new DxgiOutputDescription((int)a, ad.Description, ad.VendorId, ad.DeviceId, (ad.Flags & AdapterFlags.Software) != 0, -1, "(no outputs)", default, false, "-"));
                }
            }
        }

        return result;
    }

    /// <summary>Creates factory, one D3D11 device per adapter that owns an attached output, and one duplication per output.</summary>
    public static DxgiDuplicator Create(bool keepCache, PhaseTimer? phases)
    {
        var dup = new DxgiDuplicator(keepCache);
        try
        {
            phases?.Begin();
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            var plan = new List<(IDXGIAdapter1 Adapter, List<IDXGIOutput1> Outputs)>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                var outputs = new List<IDXGIOutput1>();
                for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                {
                    if (output.Description.AttachedToDesktop)
                    {
                        outputs.Add(output.QueryInterface<IDXGIOutput1>());
                    }

                    output.Dispose();
                }

                if (outputs.Count > 0)
                {
                    plan.Add((adapter, outputs));
                }
                else
                {
                    adapter.Dispose();
                }
            }

            phases?.Mark("factory+enum");

            if (plan.Count == 0)
            {
                throw new InvalidOperationException("DXGI enumerated no outputs attached to the desktop.");
            }

            foreach (var (adapter, _) in plan)
            {
                D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, FeatureLevels, out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
                dup._adapters.Add(new AdapterState(adapter, device, context));
            }

            phases?.Mark("D3D11CreateDevice");

            for (var i = 0; i < plan.Count; i++)
            {
                var state = dup._adapters[i];
                foreach (var output1 in plan[i].Outputs)
                {
                    var desc = output1.Description;
                    var duplication = output1.DuplicateOutput(state.Device);
                    state.Outputs.Add(new OutputState(output1, duplication, new RECT(desc.DesktopCoordinates.Left, desc.DesktopCoordinates.Top, desc.DesktopCoordinates.Right, desc.DesktopCoordinates.Bottom), desc.Rotation));
                }
            }

            phases?.Mark("DuplicateOutput");
            return dup;
        }
        catch
        {
            dup.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Captures all outputs into one virtual-desktop frame. With a warm duplicator, a WAIT_TIMEOUT means
    /// "no change since the last acquired frame" and the GPU-cached copy is used instead.
    /// </summary>
    /// <param name="requireImage">
    /// When true, frames whose LastPresentTime is 0 (no desktop image since DuplicateOutput) are released and
    /// AcquireNextFrame is called again until a real image arrives or <paramref name="timeoutMs"/> elapses.
    /// </param>
    public CaptureFrame Capture(string method, RECT bounds, uint timeoutMs, PhaseTimer? phases, DxgiFrameStats stats, bool requireImage = false)
    {
        var frame = new CaptureFrame(method, bounds);
        foreach (var adapter in _adapters)
        {
            foreach (var output in adapter.Outputs)
            {
                CaptureOutput(adapter, output, frame, timeoutMs, phases, stats, requireImage);
            }
        }

        return frame;
    }

    /// <summary>Returns the process's current local and non-local video memory usage on the duplicating adapters (bytes).</summary>
    public (ulong Local, ulong NonLocal) QueryVideoMemory()
    {
        ulong local = 0;
        ulong nonLocal = 0;
        foreach (var adapter in _adapters)
        {
            using var adapter3 = adapter.Adapter.QueryInterfaceOrNull<IDXGIAdapter3>();
            if (adapter3 is null)
            {
                continue;
            }

            local += adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local).CurrentUsage;
            nonLocal += adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal).CurrentUsage;
        }

        return (local, nonLocal);
    }

    public void Dispose()
    {
        foreach (var adapter in _adapters)
        {
            foreach (var output in adapter.Outputs)
            {
                output.Dispose();
            }

            adapter.Context.ClearState();
            adapter.Context.Flush();
            adapter.Context.Dispose();
            adapter.Device.Dispose();
            adapter.Adapter.Dispose();
        }

        _adapters.Clear();
    }

    private void CaptureOutput(AdapterState adapter, OutputState output, CaptureFrame frame, uint timeoutMs, PhaseTimer? phases, DxgiFrameStats stats, bool requireImage)
    {
        var ctx = adapter.Context;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var result = output.Duplication.AcquireNextFrame(timeoutMs, out var info, out var resource);
        while (requireImage && !output.HasImage && result.Success && info.LastPresentTime == 0)
        {
            if (!output.EverAcquired)
            {
                stats.FirstFramesWithZeroPresentTime++;
                output.EverAcquired = true;
            }

            stats.EmptyFramesSkipped++;
            resource?.Dispose();
            output.Duplication.ReleaseFrame();
            var remaining = timeoutMs - System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (remaining <= 0)
            {
                stats.FirstImageTimeouts++;
                throw new TimeoutException($"No DXGI frame with LastPresentTime != 0 within {timeoutMs} ms (static desktop after DuplicateOutput).");
            }

            result = output.Duplication.AcquireNextFrame((uint)Math.Ceiling(remaining), out info, out resource);
        }

        if (requireImage && !output.HasImage && result.Code == DxgiErrorWaitTimeout)
        {
            stats.FirstImageTimeouts++;
            throw new TimeoutException($"No DXGI frame with LastPresentTime != 0 within {timeoutMs} ms (static desktop after DuplicateOutput).");
        }

        phases?.Mark("AcquireNextFrame");
        var acquired = false;
        try
        {
            if (result.Code == DxgiErrorWaitTimeout)
            {
                if (!output.HasCache)
                {
                    throw new TimeoutException($"AcquireNextFrame timed out after {timeoutMs} ms and no cached frame exists.");
                }

                stats.CacheHits++;
                ctx.CopyResource(output.Staging!, output.Cache!);
            }
            else if (result.Failure)
            {
                if (result.Code == DxgiErrorAccessLost)
                {
                    stats.AccessLost++;
                }

                throw new InvalidOperationException($"AcquireNextFrame failed: 0x{result.Code:X8}");
            }
            else
            {
                acquired = true;
                stats.FramesAcquired++;
                if (!output.EverAcquired && info.LastPresentTime == 0)
                {
                    stats.FirstFramesWithZeroPresentTime++;
                }

                if (info.ProtectedContentMaskedOut)
                {
                    stats.ProtectedContentMaskedOut++;
                }

                output.EverAcquired = true;
                if (info.LastPresentTime != 0)
                {
                    output.HasImage = true;
                }

                using var texture = resource!.QueryInterface<ID3D11Texture2D>();
                EnsureTextures(adapter.Device, output, texture.Description);
                if (_keepCache)
                {
                    ctx.CopyResource(output.Cache!, texture);
                    output.HasCache = true;
                }

                ctx.CopyResource(output.Staging!, texture);
            }

            if (output.Rotation is not ModeRotation.Identity and not ModeRotation.Unspecified)
            {
                stats.RotatedOutputs++; // Spike does not rotate; product must rotate DXGI images for portrait outputs.
            }

            var mapped = ctx.Map(output.Staging!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                var w = Math.Min((int)output.TextureWidth, output.Desktop.Width);
                var h = Math.Min((int)output.TextureHeight, output.Desktop.Height);
                frame.Blit(mapped.DataPointer, (int)mapped.RowPitch, w, h, output.Desktop.Left, output.Desktop.Top);
            }
            finally
            {
                ctx.Unmap(output.Staging!, 0);
            }

            phases?.Mark("copy+map+readback");
        }
        finally
        {
            resource?.Dispose();
            if (acquired)
            {
                output.Duplication.ReleaseFrame();
            }
        }
    }

    private void EnsureTextures(ID3D11Device device, OutputState output, Texture2DDescription source)
    {
        if (output.Staging is not null && output.TextureWidth == source.Width && output.TextureHeight == source.Height)
        {
            return;
        }

        output.Staging?.Dispose();
        output.Cache?.Dispose();
        output.TextureWidth = source.Width;
        output.TextureHeight = source.Height;
        var staging = new Texture2DDescription
        {
            Width = source.Width,
            Height = source.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = source.Format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None,
        };
        output.Staging = device.CreateTexture2D(staging);
        if (_keepCache)
        {
            var cache = staging;
            cache.Usage = ResourceUsage.Default;
            cache.CPUAccessFlags = CpuAccessFlags.None;
            output.Cache = device.CreateTexture2D(cache);
        }
    }

    private sealed class AdapterState(IDXGIAdapter1 adapter, ID3D11Device device, ID3D11DeviceContext context)
    {
        public IDXGIAdapter1 Adapter { get; } = adapter;

        public ID3D11Device Device { get; } = device;

        public ID3D11DeviceContext Context { get; } = context;

        public List<OutputState> Outputs { get; } = [];
    }

    private sealed class OutputState(IDXGIOutput1 output, IDXGIOutputDuplication duplication, RECT desktop, ModeRotation rotation) : IDisposable
    {
        public IDXGIOutput1 Output { get; } = output;

        public IDXGIOutputDuplication Duplication { get; } = duplication;

        public RECT Desktop { get; } = desktop;

        public ModeRotation Rotation { get; } = rotation;

        public ID3D11Texture2D? Staging { get; set; }

        public ID3D11Texture2D? Cache { get; set; }

        public uint TextureWidth { get; set; }

        public uint TextureHeight { get; set; }

        public bool HasCache { get; set; }

        public bool EverAcquired { get; set; }

        public bool HasImage { get; set; }

        public void Dispose()
        {
            Staging?.Dispose();
            Cache?.Dispose();
            Duplication.Dispose();
            Output.Dispose();
        }
    }
}
