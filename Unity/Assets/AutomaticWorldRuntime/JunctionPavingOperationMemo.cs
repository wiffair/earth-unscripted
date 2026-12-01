using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Only the outer structural-rejection loop owns this memo. No map,
        // claim, engine, mutable producer operand or helper scope is retained.
        [ThreadStatic] static PavingOperationMemo activePavingOperationMemo;
        public sealed class PavingMemoSummary
        {
            public readonly long hits,misses,stores,declines,retainedPeakBytes,cachedExecuteFalseHits;
            public readonly long differenceHits,intersectionHits,helperHits,monoHits,helperStores,monoStores;
            public readonly int entries,contexts;
            public readonly long selectedLimitBytes,grantedCapacityBytes,retainedBytes;
            public readonly string settingsIdentity;
            internal PavingMemoSummary(PavingOperationMemo memo)
            {
                selectedLimitBytes=memo.CurrentAdmissionLimitBytes;grantedCapacityBytes=memo.GrantedAccountedCapacityBytes;retainedBytes=memo.retained;settingsIdentity=memo.resourceLease?.InitialSettingsIdentity;
                hits=memo.hits;misses=memo.misses;stores=memo.stores;declines=memo.declines;
                retainedPeakBytes=memo.peak;cachedExecuteFalseHits=memo.falseHits;
                differenceHits=memo.differenceHits;intersectionHits=memo.intersectionHits;
                helperHits=memo.helperHits;monoHits=memo.monoHits;helperStores=memo.helperStores;monoStores=memo.monoStores;
                entries=memo.entryCount;contexts=memo.contexts.Count;
            }
        }
        static PavingMemoSummary currentPavingMemoSummary;
        public static PavingMemoSummary CurrentPavingMemoSummary=>System.Threading.Volatile.Read(ref currentPavingMemoSummary);
        static PavingOperationMemo PavingMemoForOperation()
        {
#if USINGZ
            // This certification domain is the ordinary x/y Clipper2 build.
            return null;
#else
#if UNITY_EDITOR
            // Explicit reference proofs retain their original invocation semantics.
            if(JunctionPavingDifferenceProof!=null||JunctionPavingIntersectionProof!=null||JunctionPavingIntersectionInputsObserver!=null)return null;
#endif
            return activePavingOperationMemo;
#endif
        }

        internal sealed class PavingOperationMemo : IDisposable
        {
            readonly object gate=new object();
            internal const long MaximumBytes=128L*1024*1024; // compatibility/reference constant only
            internal readonly EarthUnscripted.MemoBudgetLease resourceLease;
            internal long CurrentAdmissionLimitBytes=>resourceLease?.AdmissionLimitBytes??0;
            internal long GrantedAccountedCapacityBytes=>resourceLease?.GrantedCapacityBytes??0;
            internal const int MaximumEntries=32768;
            const int MaximumContexts=64,MaximumPaths=83333,MaximumVertices=250000;
            // Includes collection/object headers, spare backing capacity and
            // hash-table growth, conservatively above the exact-sized raw clones.
            const long BaseBytes=4096,ContextOverhead=1024,EntryOverhead=1024;
            internal sealed class Context
            {
                internal readonly PathsD raw;internal readonly bool intersection;internal readonly ulong hash;
                internal Context(PathsD source,bool intersect,ulong identity){raw=Clone(source,0);intersection=intersect;hash=identity;}
            }
            internal sealed class Request
            {
                internal readonly Context context;internal readonly string provider;internal readonly ulong hash;
                internal readonly PathsD subject,suffix;internal readonly long bytes;
                internal PathsD output;internal bool succeeded,finished;
                internal Request(Context bound,string engine,ulong identity,PathsD input,PathsD clips,int start,long size)
                {context=bound;provider=engine;hash=identity;subject=Clone(input,0);suffix=clips==null?null:Clone(clips,start);bytes=size;}
            }
            internal readonly List<Context> contexts=new List<Context>();
            readonly Dictionary<ulong,List<Request>> entries=new Dictionary<ulong,List<Request>>();
            internal long hits,misses,stores,declines,peak=BaseBytes,falseHits,differenceHits,intersectionHits,helperHits,monoHits,helperStores,monoStores;
            internal int entryCount;
            internal long retained;bool disposed;
            internal PavingOperationMemo()
            {
                resourceLease=EarthUnscripted.PavingMemoBudgetBroker.TryAcquire();
                retained=resourceLease==null?0:BaseBytes;peak=retained;
            }
            static ulong Mix(ulong hash,ulong bits){unchecked{return (hash^bits)*1099511628211UL;}}
            // Hashes accelerate lookup only; every possible hit compares raw bits.
            static bool Describe(PathsD paths,int start,out long bytes,out ulong hash)
            {
                bytes=128;hash=14695981039346656037UL;
                if(paths==null||start<0||start>paths.Count||paths.Count>MaximumPaths)return false;
                hash=Mix(hash,(ulong)(paths.Count-start));int vertices=0;
                for(int i=start;i<paths.Count;i++)
                {
                    var path=paths[i];if(path==null||path.Count>MaximumVertices-vertices)return false;
                    vertices+=path.Count;bytes+=128L+32L*path.Count;hash=Mix(hash,(ulong)path.Count);
                    foreach(var point in path)
                    {
                        if(double.IsNaN(point.x)||double.IsInfinity(point.x)||double.IsNaN(point.y)||double.IsInfinity(point.y)||Math.Abs(point.x)>1e6||Math.Abs(point.y)>1e6)return false;
                        hash=Mix(hash,unchecked((ulong)BitConverter.DoubleToInt64Bits(point.x)));
                        hash=Mix(hash,unchecked((ulong)BitConverter.DoubleToInt64Bits(point.y)));
                    }
                }
                return true;
            }
            internal static bool Matches(PathsD current,int start,PathsD frozen,bool exactCount=true)
            {
                if(current==null||frozen==null||start<0||start>current.Count||
                    (exactCount?current.Count-start!=frozen.Count:current.Count-start<frozen.Count))return false;
                for(int i=0;i<frozen.Count;i++)
                {
                    var a=current[start+i];var b=frozen[i];if(a==null||a.Count!=b.Count)return false;
                    for(int j=0;j<b.Count;j++)if(BitConverter.DoubleToInt64Bits(a[j].x)!=BitConverter.DoubleToInt64Bits(b[j].x)||BitConverter.DoubleToInt64Bits(a[j].y)!=BitConverter.DoubleToInt64Bits(b[j].y))return false;
                }
                return true;
            }
            static PathsD Clone(PathsD source,int start)
            {
                var result=new PathsD(source.Count-start);
                for(int i=start;i<source.Count;i++)result.Add(new PathD(source[i]));
                return result;
            }
            bool Reserve(long bytes)
            {
                long limit=CurrentAdmissionLimitBytes;
                if(disposed||limit==0||bytes<0||bytes>limit-retained)return false;
                retained+=bytes;peak=Math.Max(peak,retained);return true;
            }
            internal void Decline(){lock(gate)declines++;}
            // Called only after the original fresh engine has ingested its
            // subject followed by the complete graph/clip operand successfully.
            internal Context Bind(PathsD raw,bool intersection)
            {
                lock(gate)
                {
                if(disposed||!Describe(raw,0,out long bytes,out ulong hash)){declines++;return null;}
                foreach(var context in contexts)if(context.intersection==intersection&&context.hash==hash&&Matches(raw,0,context.raw))return context;
                if(contexts.Count>=MaximumContexts||!Reserve(bytes+ContextOverhead)){declines++;return null;}
                var added=new Context(raw,intersection,hash);contexts.Add(added);return added;
            
                }
            }
            // A null request is either a verified hit (non-null output), or a
            // decline. A miss reserves/clones its raw inputs before execution.
            internal Request Begin(Context context,string provider,PathsD subject,PathsD clips,int suffixStart,out PathsD output)
            {
                lock(gate)
                {
                output=null;
                string eligibility;
                if(context!=null&&context.intersection&&!EarthUnscripted.ClipperHelper.Protocol.CanIntersection(subject,clips,out eligibility)){declines++;return null;}
                if(disposed||context==null||provider==null||provider.Length>16384||
                    !Describe(subject,0,out long subjectBytes,out ulong subjectHash)) {declines++;return null;}
                long suffixBytes=0;ulong suffixHash=0;
                if(clips!=null&&!Describe(clips,suffixStart,out suffixBytes,out suffixHash)){declines++;return null;}
                ulong hash=Mix(Mix(context.hash,subjectHash),suffixHash);
                if(entries.TryGetValue(hash,out var bucket))foreach(var candidate in bucket)
                {
                    if(candidate.context!=context||candidate.provider!=provider||!Matches(subject,0,candidate.subject)||
                        (clips==null?candidate.suffix!=null:!Matches(clips,suffixStart,candidate.suffix)))continue;
                    EarthUnscripted.ClipperHelperAdmission.ThrowIfShutdownRequested();
                    var cloned=Clone(candidate.output,0);
                    EarthUnscripted.ClipperHelperAdmission.ThrowIfShutdownRequested();
                    hits++;if(context.intersection)intersectionHits++;else differenceHits++;
                    if(provider=="original-mono")monoHits++;else helperHits++;
                    if(!candidate.succeeded)falseHits++;output=cloned;return null;
                }
                misses++;
                long bytes=EntryOverhead+subjectBytes+suffixBytes+64L+provider.Length*2L;
                if(entryCount>=MaximumEntries||!Reserve(bytes)){declines++;return null;}
                return new Request(context,provider,hash,subject,clips,suffixStart,bytes);
            
                }
            }
            internal void Abandon(Request request)
            {
                lock(gate)
                {
                if(request==null||request.finished)return;
                request.finished=true;retained-=request.bytes;
            
                }
            }
            internal void Store(Request request,PathsD subject,PathsD clips,int suffixStart,PathsD output,bool succeeded)
            {
                lock(gate)
                {
                if(request==null||request.finished)return;
                EarthUnscripted.ClipperHelperAdmission.ThrowIfShutdownRequested();
                if(disposed||!Matches(subject,0,request.subject)||
                    (clips==null?request.suffix!=null:!Matches(clips,suffixStart,request.suffix))||
                    !Describe(output,0,out long bytes,out ulong unused)||!Reserve(bytes))
                {declines++;Abandon(request);return;}
                var cloned=Clone(output,0);
                EarthUnscripted.ClipperHelperAdmission.ThrowIfShutdownRequested();
                request.output=cloned;request.succeeded=succeeded;request.finished=true;
                if(!entries.TryGetValue(request.hash,out var bucket))entries.Add(request.hash,bucket=new List<Request>());
                bucket.Add(request);entryCount++;stores++;
                if(request.provider=="original-mono")monoStores++;else helperStores++;
            
                }
            }
            public void Dispose(){lock(gate){if(disposed)return;disposed=true;try{entries.Clear();contexts.Clear();retained=0;}finally{resourceLease?.Dispose();}}}
        }
    }
}
