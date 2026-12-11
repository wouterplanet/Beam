using System.Diagnostics;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.Core.Platform;
using Interop.UIAutomationClient;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Capture;

/// <summary>
/// Finds the deepest UI Automation element under a point (CAP-01 UI element mode).
/// Starts from the frozen top-level window (ElementFromPoint would hit Beam's own overlay) and descends
/// through control-view children by bounding-rectangle containment, within a time budget.
/// Returns null for inaccessible applications so the UI falls back to manual selection (CAP-08).
/// </summary>
public sealed class UiaElementLocator : IUiElementLocator, IDisposable
{
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(400);
    private const int MaxDepth = 32;
    private const int UiaBoundingRectanglePropertyId = 30001;
    private const int UiaIsOffscreenPropertyId = 30022;
    private readonly ILogger<UiaElementLocator> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CUIAutomation8? _automation;
    private IUIAutomationCacheRequest? _cache;

    public UiaElementLocator(ILogger<UiaElementLocator> logger)
    {
        _logger = logger;
    }

    public async Task<IntRect?> FindElementBoundsAsync(IntPoint screenPoint, WindowInfo window, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(window);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // UIA client calls are made from a pool (MTA) thread, never from the UI thread.
            return await Task.Run(() => Find(screenPoint, window, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "UI Automation lookup failed");
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private IntRect? Find(IntPoint p, WindowInfo window, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        var automation = _automation ??= new CUIAutomation8();
        if (_cache is null)
        {
            _cache = automation.CreateCacheRequest();
            _cache.AddProperty(UiaBoundingRectanglePropertyId);
            _cache.AddProperty(UiaIsOffscreenPropertyId);
        }

        var current = automation.ElementFromHandleBuildCache(window.Handle, _cache);
        if (current is null)
        {
            return null;
        }

        IntRect? best = ToRect(current.CachedBoundingRectangle);
        var condition = automation.ControlViewCondition;
        for (var depth = 0; depth < MaxDepth && sw.Elapsed < Budget; depth++)
        {
            token.ThrowIfCancellationRequested();
            var children = current.FindAllBuildCache(TreeScope.TreeScope_Children, condition, _cache);
            if (children is null || children.Length == 0)
            {
                break;
            }

            IUIAutomationElement? next = null;
            IntRect nextRect = default;

            // Later siblings are usually drawn on top; prefer the smallest containing element.
            for (var i = children.Length - 1; i >= 0; i--)
            {
                var child = children.GetElement(i);
                if (child.CachedIsOffscreen != 0)
                {
                    continue;
                }

                var r = ToRect(child.CachedBoundingRectangle);
                if (r.IsEmpty || !r.Contains(p))
                {
                    continue;
                }

                if (next is null || (long)r.Width * r.Height < (long)nextRect.Width * nextRect.Height)
                {
                    next = child;
                    nextRect = r;
                }
            }

            if (next is null)
            {
                break;
            }

            current = next;
            best = nextRect;
        }

        _logger.LogTrace("UIA lookup took {Ms:F0} ms", sw.Elapsed.TotalMilliseconds);
        return best is { IsEmpty: false } b ? b.Intersect(window.Bounds) is { IsEmpty: false } clipped ? clipped : b : null;
    }

    private static IntRect ToRect(tagRECT r) => IntRect.FromLTRB(r.left, r.top, r.right, r.bottom);
}
