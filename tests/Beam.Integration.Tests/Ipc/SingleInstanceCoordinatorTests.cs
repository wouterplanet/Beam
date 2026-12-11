using Beam.Infrastructure.Ipc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Ipc;

public sealed class SingleInstanceCoordinatorTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static SingleInstanceCoordinator Create(string scope) => new(NullLogger<SingleInstanceCoordinator>.Instance, scope);

    private static string NewScope() => "beam-test-" + Guid.NewGuid().ToString("N");

    /// <summary>Named mutexes are re-entrant per thread, so the competing instance must probe from another thread.</summary>
    private static bool TryBecomePrimaryOnOtherThread(string scope)
    {
        var result = false;
        var thread = new Thread(() =>
        {
            using var other = Create(scope);
            result = other.TryBecomePrimary();
        });
        thread.Start();
        thread.Join();
        return result;
    }

    [Fact]
    public void OnlyOneInstancePerScopeIsPrimary_UntilThePrimaryExits()
    {
        var scope = NewScope();
        var primary = Create(scope);
        try
        {
            Assert.True(primary.TryBecomePrimary());
            Assert.False(TryBecomePrimaryOnOtherThread(scope));
            Assert.True(TryBecomePrimaryOnOtherThread(NewScope()));
        }
        finally
        {
            primary.Dispose();
        }

        Assert.True(TryBecomePrimaryOnOtherThread(scope));
    }

    [Fact]
    public async Task SecondaryForwardsArgumentsToPrimary()
    {
        var scope = NewScope();
        using var primary = Create(scope);
        using var secondary = Create(scope);
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.CommandReceived += (_, e) => received.TrySetResult(e.Args);
        primary.StartListening();

        Assert.True(await secondary.SendToPrimaryAsync(["--capture", "region", "multi\nline ✓"], Timeout));

        var args = await received.Task.WaitAsync(Timeout);
        Assert.Equal(new[] { "--capture", "region", "multi line ✓" }, args);
    }

    [Fact]
    public async Task PrimaryKeepsListeningAfterEachMessage()
    {
        var scope = NewScope();
        using var primary = Create(scope);
        using var secondary = Create(scope);
        var received = new List<string>();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.CommandReceived += (_, e) =>
        {
            lock (received)
            {
                received.AddRange(e.Args);
                if (received.Count == 2)
                {
                    both.TrySetResult();
                }
            }
        };
        primary.StartListening();

        Assert.True(await secondary.SendToPrimaryAsync(["first"], Timeout));
        Assert.True(await secondary.SendToPrimaryAsync(["second"], Timeout));

        await both.Task.WaitAsync(Timeout);
        Assert.Equal(new[] { "first", "second" }, received);
    }

    [Fact]
    public async Task Send_WithoutAListeningPrimary_ReturnsFalseAfterTimeout()
    {
        using var secondary = Create(NewScope());

        Assert.False(await secondary.SendToPrimaryAsync(["--capture"], TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task Send_OversizedMessage_IsRejectedAndNotDelivered()
    {
        var scope = NewScope();
        using var primary = Create(scope);
        using var secondary = Create(scope);
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.CommandReceived += (_, e) => received.TrySetResult(e.Args);
        primary.StartListening();

        Assert.False(await secondary.SendToPrimaryAsync([new string('a', 5000)], Timeout));
        Assert.True(await secondary.SendToPrimaryAsync(["after"], Timeout));

        Assert.Equal(new[] { "after" }, await received.Task.WaitAsync(Timeout));
    }
}
