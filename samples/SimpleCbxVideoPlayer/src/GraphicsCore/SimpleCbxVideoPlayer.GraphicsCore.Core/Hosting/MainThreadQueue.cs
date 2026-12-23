using System;
using System.Collections.Concurrent;
using System.Threading;

namespace SimpleCbxVideoPlayer.GraphicsCore.Hosting;

/// <summary>
/// Work waiting for the window's thread. It is that thread's synchronization context too, so an await on it
/// comes back to it.
/// </summary>
internal sealed class MainThreadQueue : SynchronizationContext
{
    private readonly ConcurrentQueue<Action> work = new();
    private readonly Action wake;

    /// <summary>Creates the queue.</summary>
    /// <param name="wake">Wakes the window's thread. Called from any thread.</param>
    internal MainThreadQueue(Action wake) => this.wake = wake;

    /// <summary>Whether anything is waiting.</summary>
    internal bool IsEmpty => work.IsEmpty;

    /// <summary>Adds work. Called from any thread.</summary>
    /// <param name="action">What to do on the window's thread.</param>
    internal void Add(Action action)
    {
        work.Enqueue(action);
        wake();
    }

    /// <summary>Does everything that is waiting. Called on the window's thread.</summary>
    internal void Drain()
    {
        while (work.TryDequeue(out Action action)) { action(); }
    }

    /// <inheritdoc />
    public override void Post(SendOrPostCallback callback, object state) => Add(() => callback(state));
}
