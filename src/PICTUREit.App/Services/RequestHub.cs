using System.Collections.Concurrent;
using PICTUREit.Core.Cli;

namespace PICTUREit.App.Services;

/// <summary>
/// Requests from the command line of this process and of later starts (single instance pipe). Starts in Explorer arrive
/// one process per selected file: batch requests of the same kind within <see cref="MergeWindow"/> become one job.
/// The pipe listens from the very first moment (before Avalonia); requests wait here until the UI attaches.
/// </summary>
public static class RequestHub
{
    public static readonly TimeSpan MergeWindow = TimeSpan.FromMilliseconds(400);

    private static readonly ConcurrentQueue<CommandLine> Pending = new();
    private static readonly object Gate = new();
    private static Action<CommandLine>? _handler;
    private static CommandLine? _batch;
    private static Timer? _timer;

    /// <summary>Called on any thread (pipe listener, Main).</summary>
    public static void Enqueue(CommandLine request)
    {
        lock (Gate)
        {
            if (request.IsBatch)
            {
                if (_batch is { } open && open.CanMergeWith(request))
                {
                    _batch = open with { Files = [.. open.Files, .. request.Files] };
                }
                else
                {
                    FlushLocked();
                    _batch = request;
                }

                // Every new part restarts the window: a slow Explorer keeps adding to the same job.
                _timer ??= new Timer(_ => Flush());
                _timer.Change(MergeWindow, Timeout.InfiniteTimeSpan);
                return;
            }

            FlushLocked();
            Pending.Enqueue(request);
            DeliverLocked();
        }
    }

    /// <summary>The UI is ready: delivers what arrived so far and everything later (handler is called on the caller's thread).</summary>
    public static void Attach(Action<CommandLine> handler)
    {
        lock (Gate)
        {
            _handler = handler;
            DeliverLocked();
        }
    }

    private static void Flush()
    {
        lock (Gate)
        {
            FlushLocked();
            DeliverLocked();
        }
    }

    private static void FlushLocked()
    {
        if (_batch is { } batch)
        {
            _batch = null;
            Pending.Enqueue(batch with { Files = batch.Files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() });
        }
    }

    private static void DeliverLocked()
    {
        if (_handler is null)
        {
            return;
        }

        while (Pending.TryDequeue(out var request))
        {
            _handler(request);
        }
    }
}
