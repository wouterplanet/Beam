using System.Collections.Concurrent;

namespace Beam.Infrastructure.Native;

/// <summary>
/// A dedicated thread with a Win32 message queue. Used for global hotkeys and clipboard ownership so that
/// neither depends on the UI thread and both keep pumping messages while the UI is busy.
/// </summary>
internal sealed unsafe class MessageLoopThread : IDisposable
{
    private const uint WmInvoke = Win32.WM_APP + 1;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread _thread;
    private uint _threadId;
    private bool _disposed;

    public MessageLoopThread(string name)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>Raised on the loop thread for thread messages (hwnd == 0), e.g. WM_HOTKEY registered without a window.</summary>
    public event Action<MSG>? ThreadMessage;

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        if (!Win32.PostThreadMessage(_threadId, WmInvoke, 0, 0))
        {
            tcs.TrySetException(new InvalidOperationException("Message loop thread is not available."));
        }

        return tcs.Task;
    }

    public T Invoke<T>(Func<T> func) =>
        Environment.CurrentManagedThreadId == _thread.ManagedThreadId ? func() : InvokeAsync(func).GetAwaiter().GetResult();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
        _ready.Dispose();
    }

    private void Run()
    {
        MSG msg;
        _threadId = Win32.GetCurrentThreadId();

        // Force creation of the thread message queue before anyone posts to it.
        Win32.PeekMessage(&msg, 0, 0, 0, Win32.PM_NOREMOVE);
        _ready.Set();
        while (Win32.GetMessage(&msg, 0, 0, 0) > 0)
        {
            if (msg.Hwnd == 0 && msg.Message == WmInvoke)
            {
                while (_queue.TryDequeue(out var action))
                {
                    action();
                }

                continue;
            }

            if (msg.Hwnd == 0)
            {
                ThreadMessage?.Invoke(msg);
                continue;
            }

            Win32.TranslateMessage(&msg);
            Win32.DispatchMessage(&msg);
        }
    }
}
