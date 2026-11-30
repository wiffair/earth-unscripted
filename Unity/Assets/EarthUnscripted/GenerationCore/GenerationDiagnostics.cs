using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace EarthUnscripted.Generation
{
    public enum GenerationDiagnosticLevel { Off, Summary, Detailed }

    /// <summary>
    /// Capture context fixed for the lifetime of a world/job. Disabled calls
    /// return before clock reads, allocation or locks. Enabled capture is bounded;
    /// a caller flushes batches on a worker rather than writing from hot queries.
    /// Times are elapsed wall intervals, never labelled thread CPU time.
    /// </summary>
    public sealed class GenerationDiagnostics
    {
        public static readonly GenerationDiagnostics Disabled = new GenerationDiagnostics(GenerationDiagnosticLevel.Off);
        const int MaximumEvents = 8192;
        readonly ConcurrentQueue<DiagnosticEvent> events = new ConcurrentQueue<DiagnosticEvent>();
        int retained;
        readonly object flushGate = new object();
        Task pendingFlush = Task.CompletedTask;
        long dropped;
        public GenerationDiagnosticLevel Level { get; }
        public bool Enabled => Level != GenerationDiagnosticLevel.Off;
        public long DroppedEvents => Interlocked.Read(ref dropped);
        public string WriteFailure { get; private set; }

        public GenerationDiagnostics(GenerationDiagnosticLevel level)
        {
            if (!Enum.IsDefined(typeof(GenerationDiagnosticLevel), level)) throw new ArgumentOutOfRangeException(nameof(level));
            Level = level;
        }

        public long Start() => Enabled ? Stopwatch.GetTimestamp() : 0;
        public void Duration(string phase, string product, long started)
        {
            if (!Enabled) return;
            Record(phase, product, (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
        }

        public void Record(string phase, string product, double elapsedMilliseconds = 0, long count = 1)
        {
            if (!Enabled) return;
            if (Interlocked.Increment(ref retained) > MaximumEvents)
            {
                Interlocked.Decrement(ref retained);
                Interlocked.Increment(ref dropped);
                return;
            }
            events.Enqueue(new DiagnosticEvent { phase = phase, product = product,
                elapsedMilliseconds = elapsedMilliseconds, count = count, monotonicTicks = Stopwatch.GetTimestamp() });
        }

        public Task FlushAsync(string path)
        {
            if (!Enabled) return Task.CompletedTask;
            lock(flushGate)
            {
                // A final flush waits behind previous writers instead of claiming
                // completion while a writer is still active. Call after producers
                // have stopped to establish the durable close boundary.
                pendingFlush=pendingFlush.ContinueWith(_=>WriteBatch(path),CancellationToken.None,
                    TaskContinuationOptions.None,TaskScheduler.Default);
                return pendingFlush;
            }
        }

        void WriteBatch(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                using (var writer = new StreamWriter(path, true))
                {
                    while (events.TryDequeue(out var item))
                    {
                        Interlocked.Decrement(ref retained);
                        writer.WriteLine(JsonConvert.SerializeObject(item));
                    }
                    writer.WriteLine(JsonConvert.SerializeObject(new { kind = "capture-status", level = Level.ToString(),
                        droppedEvents = DroppedEvents, timestampFrequency = Stopwatch.Frequency,
                        clock = "monotonic elapsed wall; intervals may overlap; not CPU time" }));
                }
            }
            catch (Exception error) { WriteFailure = error.GetType().Name + ": " + error.Message; }
        }

        sealed class DiagnosticEvent
        {
            public string phase, product;
            public double elapsedMilliseconds;
            public long count, monotonicTicks;
        }
    }
}
