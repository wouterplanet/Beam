using Beam.Core.Capture;
using Beam.Core.Platform;

namespace Beam.Infrastructure.Capture;

public sealed class Win32DisplayLayout : IDisplayLayout
{
    public IReadOnlyList<MonitorInfo> GetMonitors() => DesktopLayoutReader.GetMonitors();
}
