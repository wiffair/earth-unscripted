using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EarthUnscripted.Generation
{
    /// <summary>
    /// One producer task per immutable product key. Cancellation belongs to an
    /// individual waiter; it cannot cancel the shared producer. Call Invalidate
    /// after an input revision changes or to retry a recorded failure. In-flight
    /// tasks are never evicted or silently duplicated when the budget is full.
    /// </summary>
    public sealed class SharedProductJobs<TKey, TValue>
    {
        readonly object gate = new object();
        readonly int capacity;
        readonly Dictionary<TKey, Task<TValue>> jobs = new Dictionary<TKey, Task<TValue>>();
        public SharedProductJobs(int maximumJobs)
        {
            if (maximumJobs < 1) throw new ArgumentOutOfRangeException(nameof(maximumJobs));
            capacity = maximumJobs;
        }

        public Task<TValue> GetOrStart(TKey key, Func<Task<TValue>> produce)
        {
            TaskCompletionSource<TValue> completion;
            lock (gate)
            {
                if (jobs.TryGetValue(key, out var existing)) return existing;
                if (jobs.Count >= capacity)
                    throw new InvalidOperationException("Product job budget reached; retire an unused completed revision first");
                completion = new TaskCompletionSource<TValue>(TaskCreationOptions.RunContinuationsAsynchronously);
                jobs.Add(key, completion.Task);
            }
            _ = Complete(produce, completion);
            return completion.Task;
        }

        static async Task Complete(Func<Task<TValue>> produce, TaskCompletionSource<TValue> completion)
        {
            try { completion.TrySetResult(await produce().ConfigureAwait(false)); }
            catch (OperationCanceledException) { completion.TrySetCanceled(); }
            catch (Exception error) { completion.TrySetException(error); }
        }

        public bool Invalidate(TKey key)
        {
            lock (gate)
            {
                if (!jobs.TryGetValue(key, out var value)) return false;
                if (!value.IsCompleted) throw new InvalidOperationException("Cannot retire a running product; use a new revision key");
                return jobs.Remove(key);
            }
        }

        public static async Task<TValue> Wait(Task<TValue> shared, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!cancellation.CanBeCanceled) return await shared.ConfigureAwait(false);
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancellation.Register(() => cancelled.TrySetResult(true)))
            {
                if (await Task.WhenAny(shared, cancelled.Task).ConfigureAwait(false) != shared)
                    cancellation.ThrowIfCancellationRequested();
                cancellation.ThrowIfCancellationRequested();
                return await shared.ConfigureAwait(false);
            }
        }
    }
}
