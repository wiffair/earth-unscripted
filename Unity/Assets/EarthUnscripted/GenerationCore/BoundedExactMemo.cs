using System;
using System.Collections.Generic;

namespace EarthUnscripted.Generation
{
    /// <summary>
    /// Exact-key FIFO memo with a fixed entry budget. The caller owns threading
    /// and invalidation: never reuse across changed input revisions. No rounding,
    /// timer reads or per-hit allocations. Eviction permits bounded recomputation.
    /// This type has no Unity dependency and can be used by the offline producer.
    /// </summary>
    public sealed class BoundedExactMemo<TKey, TValue>
    {
        readonly int capacity;
        readonly Dictionary<TKey, TValue> entries = new Dictionary<TKey, TValue>();
        readonly Queue<TKey> order = new Queue<TKey>();
        public int Count => entries.Count;

        public BoundedExactMemo(int maximumEntries)
        {
            if (maximumEntries < 1) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
            capacity = maximumEntries;
        }

        public bool TryGet(TKey key, out TValue value) => entries.TryGetValue(key, out value);

        public void Store(TKey key, TValue value)
        {
            if (entries.ContainsKey(key)) { entries[key] = value; return; }
            if (entries.Count == capacity) entries.Remove(order.Dequeue());
            entries.Add(key, value);
            order.Enqueue(key);
        }

        public void Clear() { entries.Clear(); order.Clear(); }
    }
}
