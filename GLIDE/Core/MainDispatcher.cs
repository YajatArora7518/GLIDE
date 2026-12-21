using System.Collections.Concurrent;

namespace Glide.Core;

/// Executes UI Automation and simulated input off the WPF UI Dispatcher thread on an MTA thread.
/// If a hung external UIA provider blocks the active worker after cancellation/timeout, subsequent
/// commands rotate cleanly onto a fresh MTA worker so a frozen target app can never wedge Glide.
public static class MainDispatcher
{
    private sealed class WorkerSlot
    {
        public readonly BlockingCollection<Action> Queue = new();
        public readonly Thread Thread;
        public volatile int ThreadId;
        public volatile bool Busy;

        public WorkerSlot()
        {
            using var ready = new ManualResetEventSlim(false);
            Thread = new Thread(() =>
            {
                ThreadId = Environment.CurrentManagedThreadId;
                ready.Set();
                foreach (var work in Queue.GetConsumingEnumerable())
                {
                    Busy = true;
                    try { work(); } catch { }
                    finally { Busy = false; }
                }
            })
            {
                IsBackground = true,
                Name = "Glide.AutomationWorker"
            };
            Thread.SetApartmentState(ApartmentState.MTA);
            Thread.Start();
            ready.Wait();
        }
    }

    private static readonly object SlotLock = new();
    private static WorkerSlot _active = new();

    public static async Task<T> RunAsync<T>(Func<T> func, CancellationToken ct = default, int timeoutMs = 4500)
    {
        ct.ThrowIfCancellationRequested();

        WorkerSlot slot;
        lock (SlotLock)
        {
            // If a previous hung UIA call left the worker wedged, spawn a clean MTA slot without killing anything.
            if (Environment.CurrentManagedThreadId == _active.ThreadId)
                return func();

            if (_active.Busy && _active.Queue.Count == 0)
                _active = new WorkerSlot();

            slot = _active;
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelReg = ct.Register(() => tcs.TrySetCanceled(ct));

        slot.Queue.Add(() =>
        {
            if (ct.IsCancellationRequested || tcs.Task.IsCompleted)
            {
                tcs.TrySetCanceled(ct);
                return;
            }
            try { tcs.TrySetResult(func()); }
            catch (OperationCanceledException ex) { tcs.TrySetCanceled(ex.CancellationToken); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delayTask = Task.Delay(timeoutMs, timeoutCts.Token);
        var completed = await Task.WhenAny(tcs.Task, delayTask);
        if (completed == tcs.Task)
        {
            timeoutCts.Cancel();
            return await tcs.Task;
        }

        ct.ThrowIfCancellationRequested();
        lock (SlotLock)
        {
            if (ReferenceEquals(_active, slot) && slot.Busy)
                _active = new WorkerSlot();
        }
        throw new TimeoutException($"Automation worker timed out after {timeoutMs} ms");
    }

    public static Task RunAsync(Action action, CancellationToken ct = default, int timeoutMs = 4500)
    {
        return RunAsync(() =>
        {
            action();
            return true;
        }, ct, timeoutMs);
    }

    /// Runs short clipboard or WPF UI operations on the WPF Dispatcher without running UIA on it.
    public static Task RunOnUiAsync(Action action)
    {
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return d.InvokeAsync(action).Task;
    }

    public static Task<T> RunOnUiAsync<T>(Func<T> func)
    {
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess())
            return Task.FromResult(func());
        return d.InvokeAsync(func).Task;
    }
}
