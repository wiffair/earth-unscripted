using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using EarthUnscripted.Generation;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        public string GenerationDiagnosticPath { get; set; }
        sealed class ChunkCapture33b
        {
            internal string product, phase = "setup";
            internal long phaseStarted, activeStarted;
            internal bool inStep;
            internal double activeMilliseconds;
        }
        ChunkCapture33b chunkCapture33b;
        int chunksUntilFlush33b;

        // Disabled path returns the original iterator directly. In particular,
        // no wrapper state, timestamps, formatting or writer is created.
        IEnumerator BuildChunk(Vector2Int key)
        {
            var core = BuildChunkCore(key);
            return GenerationCapture.Enabled ? CaptureChunk33b(core, key) : core;
        }

        IEnumerator CaptureChunk33b(IEnumerator core, Vector2Int key)
        {
            var state = new ChunkCapture33b { product = key.x + "," + key.y, phaseStarted = Stopwatch.GetTimestamp() };
            long groundHits = groundHits33b, groundMisses = groundMisses33b, portalHits = portalHits33b, portalMisses = portalMisses33b;
            chunkCapture33b = state;
            if (requestedAt.TryGetValue(key, out double requested))
                GenerationCapture.Record("chunk.queue-wall", state.product, Math.Max(0, life.Elapsed.TotalMilliseconds - requested));
            var rows=CaptureRows33b(core,state);
            bool complete=false;
            try
            {
                while(rows.MoveNext())yield return rows.Current;
                complete=true;
            }
            finally
            {
                (rows as IDisposable)?.Dispose();
                CaptureStage33b("finished");
                GenerationCapture.Record(complete?"chunk.completed":"chunk.interrupted",state.product);
                if (GenerationCapture.Level == GenerationDiagnosticLevel.Detailed)
                {
                    GenerationCapture.Record("ground.memo-hit", state.product, count: groundHits33b - groundHits);
                    GenerationCapture.Record("ground.calculated", state.product, count: groundMisses33b - groundMisses);
                    GenerationCapture.Record("portal.memo-hit", state.product, count: portalHits33b - portalHits);
                    GenerationCapture.Record("portal.calculated", state.product, count: portalMisses33b - portalMisses);
                }
                chunkCapture33b = null;
                if (++chunksUntilFlush33b >= 16 && !string.IsNullOrEmpty(GenerationDiagnosticPath))
                {
                    chunksUntilFlush33b = 0;
                    _ = GenerationCapture.FlushAsync(GenerationDiagnosticPath);
                }
            }
        }

        IEnumerator CaptureRows33b(IEnumerator core, ChunkCapture33b state)
        {
            var stack=new Stack<IEnumerator>();stack.Push(core);
            try
            {
                while (stack.Count>0)
                {
                    var current=stack.Peek();
                    state.inStep = true; state.activeStarted = Stopwatch.GetTimestamp();
                    bool next;
                    try { next = current.MoveNext(); }
                    finally
                    {
                        state.activeMilliseconds += Milliseconds33b(Stopwatch.GetTimestamp() - state.activeStarted);
                        state.inStep = false;
                    }
                    if (!next){stack.Pop();(current as IDisposable)?.Dispose();continue;}
                    if (current.Current is IEnumerator nested)stack.Push(nested);
                    else yield return current.Current;
                }
            }
            finally { while(stack.Count>0)(stack.Pop() as IDisposable)?.Dispose(); }
        }

        void CaptureStage33b(string phase)
        {
            var state = chunkCapture33b;
            if (state == null) return;
            long now = Stopwatch.GetTimestamp();
            if (state.inStep) state.activeMilliseconds += Milliseconds33b(now - state.activeStarted);
            GenerationCapture.Record("chunk." + state.phase + ".wall", state.product, Milliseconds33b(now - state.phaseStarted));
            GenerationCapture.Record("chunk." + state.phase + ".iterator-active", state.product, state.activeMilliseconds);
            state.phase = phase; state.phaseStarted = state.activeStarted = now; state.activeMilliseconds = 0;
        }

        static double Milliseconds33b(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        public System.Threading.Tasks.Task FlushGenerationDiagnostics33b() =>
            !GenerationCapture.Enabled || string.IsNullOrEmpty(GenerationDiagnosticPath)
                ? System.Threading.Tasks.Task.CompletedTask : GenerationCapture.FlushAsync(GenerationDiagnosticPath);
    }
}
