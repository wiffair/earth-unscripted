using System;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using UnityEngine;

namespace EarthUnscripted
{
    // Bounded memory-only diagnostics, enabled explicitly in settings or an isolated proof.
    // Never opens a profile or writes a log itself.
    public static class WorkTelemetry
    {
        const int Limit=2048;
        static readonly bool Requested=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedLightweightTiming")<0 && (Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedDisableWorkTelemetry")<0 && (Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedAppearanceProof")>=0 || Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedBetaSmoke")>=0));
        static readonly Queue<Event> events=new Queue<Event>();
        public static int Dropped { get; private set; }
        static bool runtimeEnabled;
        static readonly bool ExplicitlyDisabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedDisableWorkTelemetry")>=0;
        public static void SetRuntimeEnabled(bool value)
        {if(runtimeEnabled==value)return;runtimeEnabled=value;if(!value)Clear();}
        [Serializable] public sealed class Event
        {
            public string operation,context;public int frame,renderedFrame;public double realtimeSeconds,milliseconds;public long allocatedBytes,allocationCount;
        }
        static readonly bool AggregateRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedAggregateTiming")>=0;
        public static bool AggregateEnabled=>AggregateRequested&&!ExplicitlyDisabled;
        const int AggregateFrameLimit=64,AggregateOperationLimit=128,AggregateNameLimit=128;
        [Serializable] public sealed class OperationAggregate
        {public string operation;public long count;public double sumMilliseconds,maximumMilliseconds;}
        [Serializable] public sealed class FrameAggregate
        {public int frame,renderedFrame;public long omittedCalls;public OperationAggregate[] operations;}
        sealed class AggregateStorage
        {
            internal int frame=-1,renderedFrame,count;internal long omittedCalls;
            internal readonly string[] names=new string[AggregateOperationLimit];
            internal readonly long[] calls=new long[AggregateOperationLimit];
            internal readonly double[] sum=new double[AggregateOperationLimit],maximum=new double[AggregateOperationLimit];
            internal void Reset(int nextFrame,int nextRenderedFrame)
            {frame=nextFrame;renderedFrame=nextRenderedFrame;count=0;omittedCalls=0;Array.Clear(names,0,names.Length);Array.Clear(calls,0,calls.Length);Array.Clear(sum,0,sum.Length);Array.Clear(maximum,0,maximum.Length);}
        }
        // Explicit CLI only. All hot-path arrays are allocated once, never per scope.
        // The ring retains at most64 observed frames and128 names (<=128 chars) per frame.
        static readonly AggregateStorage[] aggregateFrames=CreateAggregateFrames();
        static AggregateStorage[] CreateAggregateFrames()
        {if(!AggregateRequested)return null;var frames=new AggregateStorage[AggregateFrameLimit];for(int i=0;i<frames.Length;i++)frames[i]=new AggregateStorage();return frames;}
        static int aggregateCursor=-1;
        static void AddAggregate(string name,int sourceFrame,int sourceRenderedFrame,double milliseconds)
        {
            if(!AggregateEnabled||aggregateFrames==null)return;
            // Scope start frame is the attribution frame. All writers use Unity's
            // main-thread scopes; frame/render counts are never read by snapshot IO.
            AggregateStorage row=null;
            if(aggregateCursor>=0&&aggregateFrames[aggregateCursor].frame==sourceFrame)row=aggregateFrames[aggregateCursor];
            else
            {
                // A scope can finish after a newer nested frame. Reuse its retained
                // frame without advancing/evicting newer rows; unknown old frames drop.
                for(int i=0;i<aggregateFrames.Length;i++)if(aggregateFrames[i].frame==sourceFrame){row=aggregateFrames[i];break;}
                if(row==null)
                {
                    if(aggregateCursor>=0&&sourceFrame<aggregateFrames[aggregateCursor].frame)return;
                    aggregateCursor=(aggregateCursor+1)%AggregateFrameLimit;row=aggregateFrames[aggregateCursor];row.Reset(sourceFrame,sourceRenderedFrame);
                }
            }
            if(string.IsNullOrEmpty(name)||name.Length>AggregateNameLimit){if(row.omittedCalls<long.MaxValue)row.omittedCalls++;return;}
            int index=0;for(;index<row.count;index++)if(string.Equals(row.names[index],name,StringComparison.Ordinal))break;
            if(index==row.count)
            {if(row.count==AggregateOperationLimit){if(row.omittedCalls<long.MaxValue)row.omittedCalls++;return;}row.names[index]=name;row.count++;}
            if(row.calls[index]<long.MaxValue)row.calls[index]++;
            row.sum[index]+=milliseconds;row.maximum[index]=Math.Max(row.maximum[index],milliseconds);
        }
        // Detached bounded snapshots only. Nested scope sums overlap and MUST NOT
        // be added across operation names; current frame may still be partial.
        public static FrameAggregate[] CaptureAggregates()
        {
            if(!AggregateEnabled||aggregateFrames==null||aggregateCursor<0)return Array.Empty<FrameAggregate>();
            int count=0;for(int i=0;i<aggregateFrames.Length;i++)if(aggregateFrames[i].frame>=0)count++;
            var result=new FrameAggregate[count];int at=0;
            for(int offset=1;offset<=AggregateFrameLimit;offset++)
            {
                var row=aggregateFrames[(aggregateCursor+offset)%AggregateFrameLimit];if(row.frame<0)continue;
                var operations=new OperationAggregate[row.count];
                for(int i=0;i<operations.Length;i++)operations[i]=new OperationAggregate{operation=row.names[i],count=row.calls[i],sumMilliseconds=row.sum[i],maximumMilliseconds=row.maximum[i]};
                result[at++]=new FrameAggregate{frame=row.frame,renderedFrame=row.renderedFrame,omittedCalls=row.omittedCalls,operations=operations};
            }
            return result;
        }
        public readonly struct Scope : IDisposable
        {
            readonly string operation,aggregateOperation,context;readonly double minimumMilliseconds;readonly long started,allocationStart;readonly int frame,renderedFrame;readonly double realtime;
#if DEVELOPMENT_BUILD
            readonly bool sampled;
#endif
            internal Scope(string name,string detail,double minimum)
            {
                bool enabled=Enabled,aggregate=AggregateEnabled;
#if DEVELOPMENT_BUILD
                sampled=enabled&&UnityEngine.Profiling.Profiler.enabled;
                if(sampled)UnityEngine.Profiling.Profiler.BeginSample(name);
#endif
                operation=enabled?name:null;aggregateOperation=aggregate?name:null;context=detail;minimumMilliseconds=minimum;started=enabled||aggregate?Stopwatch.GetTimestamp():0;
                frame=enabled||aggregate?Time.frameCount:0;renderedFrame=enabled||aggregate?Time.renderedFrameCount:0;
                realtime=enabled?Time.realtimeSinceStartupAsDouble:0;
                allocationStart=enabled?GC.GetAllocatedBytesForCurrentThread():0;
            }
            public void Dispose()
            {
#if DEVELOPMENT_BUILD
                if(sampled)UnityEngine.Profiling.Profiler.EndSample();
#endif
                if(operation==null&&aggregateOperation==null)return;double duration=(Stopwatch.GetTimestamp()-started)*1000d/Stopwatch.Frequency;
                if(aggregateOperation!=null)AddAggregate(aggregateOperation,frame,renderedFrame,duration);
                if(operation==null)return;
                long allocated=GC.GetAllocatedBytesForCurrentThread()-allocationStart,allocationCount=-1;
                // Release players do not expose the native GC.Alloc counter.
                // Creating/destroying one for every measured scope contends on
                // the profiler's native mutex and can create the hitch measured.
                // Dedicated allocation tests own their separate recorder lifetime.
                // Mono may also return zero for .NET bytes: report unavailable.
                if(allocated==0)allocated=-1;
                if(duration<minimumMilliseconds&&allocated<1024*1024&&allocationCount<1024)return;
                if(events.Count==Limit){events.Dequeue();Dropped++;}
                events.Enqueue(new Event{operation=operation,context=context,frame=frame,renderedFrame=renderedFrame,realtimeSeconds=realtime,milliseconds=duration,allocatedBytes=allocated,allocationCount=allocationCount});
            }
        }
        public static bool Enabled=>!ExplicitlyDisabled&&(runtimeEnabled||(Requested&&!string.IsNullOrEmpty(PlayerProfile.StorageOverride)));
        public static IEnumerator WrapCoroutine(IEnumerator routine)=>Enabled?TraceCoroutine(routine):routine;
        static IEnumerator TraceCoroutine(IEnumerator routine)
        {
            string operation="coroutine."+routine.GetType().Name;
            try
            {
                while(true)
                {
                    bool more;object current=null;
                    using(Measure(operation,null,8))
                    {more=routine.MoveNext();if(more)current=routine.Current;}
                    if(!more)yield break;
                    if(current is IEnumerator nested)yield return TraceCoroutine(nested);else yield return current;
                }
            }
            finally{(routine as IDisposable)?.Dispose();}
        }
        public static Scope Measure(string operation,string context=null,double minimumMilliseconds=0)=>new Scope(operation,context,minimumMilliseconds);
        public static Event[] Capture()=>events.ToArray();
        public static void Clear(){events.Clear();Dropped=0;}
    }
}
