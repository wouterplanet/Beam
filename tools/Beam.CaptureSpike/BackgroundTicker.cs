namespace Beam.CaptureSpike;

/// <summary>Keeps the synthetic scene's ticker repainting on a background thread to simulate an animating desktop.</summary>
internal sealed class BackgroundTicker : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _stop;
    private int _ticks;

    public BackgroundTicker(SyntheticScene scene)
    {
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                scene.Tick();
                Interlocked.Increment(ref _ticks);
            }
        })
        {
            IsBackground = true,
            Name = "Beam.CaptureSpike background ticker",
        };
        _thread.Start();
    }

    /// <summary>Stops the ticker and returns the number of repaints performed.</summary>
    public int Stop()
    {
        _stop = true;
        _thread.Join();
        return Volatile.Read(ref _ticks);
    }

    public void Dispose() => Stop();
}
