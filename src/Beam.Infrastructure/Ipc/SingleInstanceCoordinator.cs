using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Ipc;

public sealed class CommandReceivedEventArgs(IReadOnlyList<string> args) : EventArgs
{
    public IReadOnlyList<string> Args { get; } = args;
}

/// <summary>
/// Ensures one Beam instance per user session. Later launches (e.g. the desktop shortcut) forward their
/// arguments over a current-user-only named pipe and exit.
/// </summary>
public sealed class SingleInstanceCoordinator : IDisposable
{
    private const int MaxMessageBytes = 4096;
    private readonly ILogger<SingleInstanceCoordinator> _logger;
    private readonly string _pipeName;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private bool _ownsMutex;

    public SingleInstanceCoordinator(ILogger<SingleInstanceCoordinator> logger, string? scope = null)
    {
        _logger = logger;
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((scope ?? "default") + "|" + Environment.UserDomainName + "\\" + Environment.UserName)))[..16];
        _pipeName = "WouterPlanet.Beam." + id;
        _mutex = new Mutex(false, @"Local\WouterPlanet.Beam." + id);
    }

    public event EventHandler<CommandReceivedEventArgs>? CommandReceived;

    /// <summary>True when this process is the primary instance.</summary>
    public bool TryBecomePrimary()
    {
        try
        {
            _ownsMutex = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
        }

        return _ownsMutex;
    }

    public void StartListening() => _ = Task.Run(ListenLoopAsync);

    /// <summary>Send arguments to the primary instance. Returns false when it cannot be reached.</summary>
    public async Task<bool> SendToPrimaryAsync(IReadOnlyList<string> args, TimeSpan timeout)
    {
        // Reject before connecting: an empty connection would be delivered to the primary as an empty command.
        var payload = Encoding.UTF8.GetBytes(string.Join('\n', args.Select(a => a.Replace('\n', ' '))));
        if (payload.Length > MaxMessageBytes)
        {
            return false;
        }

        try
        {
            await using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            using var cts = new CancellationTokenSource(timeout);
            await client.ConnectAsync(cts.Token);
            await client.WriteAsync(payload, cts.Token);
            await client.FlushAsync(cts.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not reach the running Beam instance");
            return false;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Released from a different thread than the one that acquired it; the OS releases it at exit.
            }
        }

        _mutex.Dispose();
        _cts.Dispose();
    }

    private async Task ListenLoopAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(token);
                using var buffer = new MemoryStream();
                var chunk = new byte[1024];
                int read;
                while ((read = await server.ReadAsync(chunk, token)) > 0 && buffer.Length <= MaxMessageBytes)
                {
                    buffer.Write(chunk, 0, read);
                }

                if (buffer.Length > MaxMessageBytes)
                {
                    continue;
                }

                var args = Encoding.UTF8.GetString(buffer.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                CommandReceived?.Invoke(this, new CommandReceivedEventArgs(args));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Instance pipe error");
                await Task.Delay(200, CancellationToken.None);
            }
        }
    }
}
