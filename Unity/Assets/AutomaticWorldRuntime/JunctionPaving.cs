using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Clipper2Lib;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Immutable opt-in progress; numeric threads never call Unity APIs or read profiles.
        public sealed class PavingWorkSnapshot
        {
            public readonly int tileX,tileZ,pass,owner;public readonly long differences,intersections;public readonly string stage;
            internal PavingWorkSnapshot(Map map,int currentPass,int currentOwner,long diff,long intersect,string currentStage){tileX=map.tileX;tileZ=map.tileZ;pass=currentPass;owner=currentOwner;differences=diff;intersections=intersect;stage=currentStage;}
        }
        static PavingWorkSnapshot currentPavingWork;
        public static PavingWorkSnapshot CurrentPavingWork=>System.Threading.Volatile.Read(ref currentPavingWork);
        // Root diagnostic observer is null in ordinary calls; receives bounded immutable snapshots.
        public static Action<PavingWorkSnapshot> PavingWorkObserver;
        [ThreadStatic] static Map pavingProgressMap;
        [ThreadStatic] static int pavingProgressPass,pavingProgressOwner;
        [ThreadStatic] static long pavingProgressDiff,pavingProgressIntersect,pavingProgressTicks;
        static void PavingProgress(string stage,bool force=false)
        {
            if(force&&DenseDiagnosticsEnabled)DenseStage(stage);
            if(pavingProgressMap==null||(EarthUnscripted.ClipperHelperAdmission.Config==null&&PavingWorkObserver==null))return;
            long now=System.Diagnostics.Stopwatch.GetTimestamp();if(!force&&now-pavingProgressTicks<System.Diagnostics.Stopwatch.Frequency*2)return;pavingProgressTicks=now;
            var snapshot=new PavingWorkSnapshot(pavingProgressMap,pavingProgressPass,pavingProgressOwner,pavingProgressDiff,pavingProgressIntersect,stage);
            System.Threading.Volatile.Write(ref currentPavingWork,snapshot);PavingWorkObserver?.Invoke(snapshot);
            if(DenseDiagnosticsEnabled)DenseProgress();
        }
        // Membership is created from the same map/node that generates the polygon,
        // never inferred later from the closest rendered asphalt.
        public sealed class PavingOwnership
        {
            public readonly string NodeId;
            public readonly Vector3 Anchor;
            internal readonly (Feature f,int i)[] entries;
            internal readonly int CacheIndex;
            readonly string[] sourceIds;
            public readonly IReadOnlyList<string> SourceIds;
            public int Layer=>0;
            public string Level=>"0";
            internal PavingOwnership(string node,(Feature f,int i)[] members,int index)
            {
                NodeId=node;Anchor=members[0].f.points[members[0].i];entries=((Feature f,int i)[])members.Clone();CacheIndex=index;
                sourceIds=members.Select(e=>e.f.sourceId).Where(id=>!string.IsNullOrEmpty(id)).Distinct().OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                SourceIds=Array.AsReadOnly(sourceIds);
            }
            public bool Supports(string sourceId,int layer,bool bridge,bool tunnel)
            // The sole constructor copies, deduplicates and sorts these private
            // IDs with the same ordinal comparer; cache restore uses it too.
            {return layer==0&&!bridge&&!tunnel&&!string.IsNullOrEmpty(sourceId)&&Array.BinarySearch(sourceIds,sourceId,StringComparer.Ordinal)>=0;}
            // A neighboring source core can hold an independent instance of the
            // same member. Require its exact node and 3D anchor, not CLR identity
            // and not a source-way label shared by a remote loop fragment.
            public bool SupportsNodes(string sourceId,int layer,bool bridge,bool tunnel,IReadOnlyList<string> nodes,IReadOnlyList<Vector3> points)
            {
                if(!Supports(sourceId,layer,bridge,tunnel)||nodes==null||points==null||nodes.Count!=points.Count)return false;
                for(int i=0;i<nodes.Count;i++)if(nodes[i]==NodeId&&(points[i]-Anchor).sqrMagnitude<=.01f)return true;
                return false;
            }
            internal bool SupportsFeature(Feature feature)
                =>feature!=null&&(string.IsNullOrEmpty(feature.level)||feature.level=="0")&&
                  SupportsNodes(feature.sourceId,feature.layer,feature.bridge,feature.tunnel,feature.sourceNodeIds,feature.points);
        }
        static PavingOwnership[] PavingOwners(Map source)
        {
            var nodes=new SortedDictionary<string,List<(Feature f,int i)>>(StringComparer.Ordinal);
            foreach(var f in source.features)
            {
                if(f.category!="road"||f.bridge||f.tunnel||f.layer!=0||!string.IsNullOrEmpty(f.level)&&f.level!="0")continue;
                for(int i=0;i<(f.sourceNodeIds?.Length??0)&&i<f.points.Length;i++)
                {
                    string node=f.sourceNodeIds[i];if(node==null||!node.StartsWith("osm:",StringComparison.Ordinal))continue;
                    if(!nodes.TryGetValue(node,out var list))nodes[node]=list=new List<(Feature,int)>();list.Add((f,i));
                }
            }
            var result=new List<PavingOwnership>();
            foreach(var pair in nodes)
            {
                var entries=pair.Value.OrderBy(e=>e.f.id,StringComparer.Ordinal).ThenBy(e=>e.f.sourceId,StringComparer.Ordinal).ThenBy(e=>e.i).ThenBy(e=>e.f.points[e.i].x).ThenBy(e=>e.f.points[e.i].z).ThenBy(e=>e.f.points[e.i].y).ToArray();
                if(entries.Select(e=>e.f.sourceId).Distinct().Count()<2)continue;
                // The source-node label alone cannot flatten stacked or corrupt
                // members. These must also share the actual 3D source anchor.
                var anchor=entries[0].f.points[entries[0].i];
                if(entries.Any(e=>(e.f.points[e.i]-anchor).sqrMagnitude>.01f))continue;
                result.Add(new PavingOwnership(pair.Key,entries,result.Count));
            }
            return result.ToArray();
        }
        public enum PavingEdgeKind {Internal=0,PhysicalPerimeter=1}
        public sealed class PavingPatch {
            public PavingOwnership Ownership {get;internal set;}
            internal float[] surfaceHeights;
            // Generation-only provenance before float mesh canonicalization.
            // Never a replacement for the emitted outline/collision geometry.
            internal PathD sourceOutline;
            internal PavingEdgeKind[] edgeKinds;
            public PavingEdgeKind EdgeKind(int edge)=>edgeKinds==null?PavingEdgeKind.Internal:edgeKinds[edge];
 public PathD outline;public PathsD triangles;public bool island;public double minX,maxX,minZ,maxZ;public Path64 integerOutline;
            public bool Contains(float x,float z)
            {if(integerOutline==null)integerOutline=Clipper.ScalePath64(outline,1000);return Clipper.PointInPolygon(new Point64(new PointD(x,z),1000),integerOutline)!=PointInPolygonResult.IsOutside;}
            // Runtime query index only: exact bounds of the SAME quantized
            // polygon used by Contains, prepared before map publication. They
            // do not change outline, triangulation, heights or cache payloads.
            Path64 queryBoundsOutline;
            long queryMinX,queryMaxX,queryMinZ,queryMaxZ;
            internal void PrepareQueryBounds()
            {
                queryBoundsOutline=null;
                var polygon=integerOutline;if(polygon==null||polygon.Count==0)return;
                long minX=polygon[0].X,maxX=minX,minZ=polygon[0].Y,maxZ=minZ;
                for(int i=1;i<polygon.Count;i++)
                {var point=polygon[i];if(point.X<minX)minX=point.X;if(point.X>maxX)maxX=point.X;if(point.Y<minZ)minZ=point.Y;if(point.Y>maxZ)maxZ=point.Y;}
                queryMinX=minX;queryMaxX=maxX;queryMinZ=minZ;queryMaxZ=maxZ;
                queryBoundsOutline=polygon;
            }
            internal bool MayContainQueryPoint(Point64 point)
            {
                // An unprepared or replaced lazy cache must fail open to the
                // original polygon test, never borrow another polygon's bounds.
                return queryBoundsOutline==null||!ReferenceEquals(queryBoundsOutline,integerOutline)||
                    point.X>=queryMinX&&point.X<=queryMaxX&&point.Y>=queryMinZ&&point.Y<=queryMaxZ;
            }
            internal bool Contains(Point64 point)
            {if(integerOutline==null)integerOutline=Clipper.ScalePath64(outline,1000);return Clipper.PointInPolygon(point,integerOutline)!=PointInPolygonResult.IsOutside;}
        }
        static PathD Positive(IEnumerable<Vector3> points)
        {var p=new PathD(points.Select(v=>new PointD(v.x,v.z)));if(Clipper.Area(p)<0)p.Reverse();return p;}
        static PathD Hull(List<Vector3> input)
        {
            var p=input.Select(v=>new PointD(v.x,v.z)).OrderBy(v=>v.x).ThenBy(v=>v.y).ToList();var h=new PathD();
            double Cross(PointD a,PointD b,PointD c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
            foreach(var v in p){while(h.Count>=2&&Cross(h[h.Count-2],h[h.Count-1],v)<=0)h.RemoveAt(h.Count-1);h.Add(v);}int n=h.Count;
            for(int i=p.Count-2;i>=0;i--){var v=p[i];while(h.Count>n&&Cross(h[h.Count-2],h[h.Count-1],v)<=0)h.RemoveAt(h.Count-1);h.Add(v);}if(h.Count>1)h.RemoveAt(h.Count-1);return h;
        }
        static float LineDistance(Feature f,PointD p)
        {float best=float.MaxValue;for(int i=1;i<f.points.Length;i++){var a=f.points[i-1];var b=f.points[i];var d=new Vector2(b.x-a.x,b.z-a.z);float t=Mathf.Clamp01(Vector2.Dot(new Vector2((float)p.x-a.x,(float)p.y-a.z),d)/Mathf.Max(.00001f,d.sqrMagnitude));best=Mathf.Min(best,Vector2.Distance(new Vector2((float)p.x,(float)p.y),new Vector2(a.x,a.z)+d*t));}return best;}
        // Slice at every contour vertex height. Between adjacent slices the
        // sorted boundary edges form exact trapezoids, including holes and
        // contours touching at a point; no diagonal can cut across an island.
        static PathsD PavingTriangles(PathsD contours)
        {
            var levels=contours.SelectMany(p=>p).Select(p=>p.y).Distinct().OrderBy(v=>v).ToArray();var triangles=new PathsD();
            var edges=new List<(PointD a,PointD b)>();foreach(var p in contours)for(int i=0;i<p.Count;i++){var a=p[i];var b=p[(i+1)%p.Count];if(Math.Abs(a.y-b.y)>1e-9)edges.Add((a,b));}
            double X((PointD a,PointD b) e,double y)=>e.a.x+(e.b.x-e.a.x)*(y-e.a.y)/(e.b.y-e.a.y);
            void Triangle(PointD a,PointD b,PointD c){var t=new PathD{a,b,c};double area=Clipper.Area(t);if(Math.Abs(area)<1e-10)return;if(area<0)t.Reverse();triangles.Add(t);}
            for(int i=1;i<levels.Length;i++)
            {
                double low=levels[i-1],high=levels[i],middle=(low+high)*.5;
                var crossing=edges.Where(e=>middle>Math.Min(e.a.y,e.b.y)&&middle<Math.Max(e.a.y,e.b.y)).OrderBy(e=>X(e,middle)).ToArray();
                if(crossing.Length%2!=0)throw new InvalidOperationException("Unclosed junction paving contour");
                for(int j=0;j<crossing.Length;j+=2){var l=crossing[j];var r=crossing[j+1];var a=new PointD(X(l,low),low);var b=new PointD(X(r,low),low);var c=new PointD(X(r,high),high);var d=new PointD(X(l,high),high);Triangle(a,b,c);Triangle(a,c,d);}
            }
            if(Math.Abs(Clipper.Area(triangles)-Clipper.Area(contours))>.005)throw new InvalidOperationException("Junction paving triangle area mismatch");return triangles;
        }
        // One immutable broad phase per planning call. Bounds include every
        // actual contour vertex (including profile offsets and long segments).
        // Unknown bounds stay in every nonempty query. Results retain producer
        // order, so removing disjoint clips cannot reorder overlapping clips.
        internal sealed class PavingBoundsIndex<T>
        {
            sealed class Item
            {
                internal T value;internal int order;
                internal double left,top,right,bottom;
            }
            sealed class Node
            {
                internal double left,top,right,bottom;
                internal Node first,second;internal Item[] items;
            }
            readonly Node root;readonly Item[] unknown;
            internal bool IsEmpty=>root==null&&unknown.Length==0;
            static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
            static bool Bounds(PathsD paths,out double left,out double top,out double right,out double bottom)
            {
                left=top=double.PositiveInfinity;right=bottom=double.NegativeInfinity;
                if(paths==null)return false;
                foreach(var path in paths)foreach(var p in path)
                {
                    if(!Finite(p.x)||!Finite(p.y))return false;
                    left=Math.Min(left,p.x);right=Math.Max(right,p.x);top=Math.Min(top,p.y);bottom=Math.Max(bottom,p.y);
                }
                return Finite(left)&&Finite(top)&&Finite(right)&&Finite(bottom);
            }
            internal PavingBoundsIndex(IEnumerable<T> values,Func<T,PathsD> contours)
            {
                var known=new List<Item>();var uncertain=new List<Item>();int order=0;
                foreach(var value in values)
                {
                    var item=new Item{value=value,order=order++};var paths=contours(value);
                    if(Bounds(paths,out item.left,out item.top,out item.right,out item.bottom))known.Add(item);else uncertain.Add(item);
                }
                unknown=uncertain.ToArray();root=Build(known.ToArray());
            }
            static Node Build(Item[] items)
            {
                if(items.Length==0)return null;
                var node=new Node{left=items.Min(i=>i.left),top=items.Min(i=>i.top),right=items.Max(i=>i.right),bottom=items.Max(i=>i.bottom)};
                if(items.Length<=8){node.items=items;return node;}
                bool x=node.right-node.left>=node.bottom-node.top;
                Array.Sort(items,(a,b)=>{int c=(x?a.left*.5+a.right*.5:a.top*.5+a.bottom*.5).CompareTo(x?b.left*.5+b.right*.5:b.top*.5+b.bottom*.5);return c!=0?c:a.order.CompareTo(b.order);});
                int middle=items.Length/2;node.first=Build(items.Take(middle).ToArray());node.second=Build(items.Skip(middle).ToArray());return node;
            }
            internal IEnumerable<T> Query(PathsD subject,double expansion=0)
            {
                if(subject.Count==0)return Array.Empty<T>();
                bool bounded=Bounds(subject,out double left,out double top,out double right,out double bottom);
                var found=new List<Item>(unknown);
                void Visit(Node node)
                {
                    if(node==null)return;
                    if(bounded&&(node.left>right+expansion||node.right<left-expansion||node.top>bottom+expansion||node.bottom<top-expansion))return;
                    if(node.items!=null)
                    {
                        foreach(var item in node.items)if(!bounded||item.left<=right+expansion&&item.right>=left-expansion&&item.top<=bottom+expansion&&item.bottom>=top-expansion)found.Add(item);
                    }
                    else{Visit(node.first);Visit(node.second);}
                }
                Visit(root);return found.OrderBy(i=>i.order).Select(i=>i.value);
            }
        }
        internal sealed class PavingObstacleClip
        {
            internal PathsD footprint,inflated;
            internal PathsD Inflated
            {
                get
                {
                    if(footprint==null)throw new InvalidOperationException("Missing junction blocker footprint");
                    lock(this)return inflated??(inflated=Clipper.InflatePaths(footprint,.35,JoinType.Round,EndType.Polygon));
                }
            }
        }
        // Work on mapped same-level connections, never an arbitrary X/Z crossing.
        // Existing closed pockets are protected before adding junction pavement.
        public static List<PavingPatch> PlanJunctionPaving(Map source,StructuralGroundInputs structuralGround=null)
        {
            ThrowIfJunctionCanceled();
            InitializeSurfaceJoins(source);
            return PlanInitializedJunctionPaving(source,structuralGround);
        }
        static List<PavingPatch> PlanInitializedJunctionPaving(Map source,StructuralGroundInputs structuralGround)
        {
            var rejected=new HashSet<string>(StringComparer.Ordinal);
            int limit=(int)Math.Min(131072L,source.features.Sum(f=>(long)f.points.Length)*3+1);
            var previousPreparation=activePavingPreparation;
            var previousMemo=activePavingOperationMemo;
            var operationMemo=new PavingOperationMemo();activePavingOperationMemo=operationMemo;
            var previousOptionalCapture=optionalPavingCapture;
            var optionalCapture=source.optionalGenerationCapture!=null&&source.optionalGenerationCapture.Enabled?new OptionalPavingCapture(source):null;
            optionalPavingCapture=optionalCapture;
            try
            {
            activePavingPreparation=previousPreparation??BuildPavingPreparation(source);
            for(int pass=0;pass<=limit;pass++)
            {
                if(optionalCapture!=null)optionalCapture.passes++;
                ThrowIfJunctionCanceled();
                pavingProgressMap=(EarthUnscripted.ClipperHelperAdmission.Config!=null||PavingWorkObserver!=null)?source:null;pavingProgressPass=pass;pavingProgressOwner=0;pavingProgressDiff=0;pavingProgressIntersect=0;PavingProgress("planning",true);
                var result=PlanJunctionPavingCore(source,rejected,out var shapes);
                ThrowIfJunctionCanceled();
                PavingProgress("structural-validation",true);
                var blocked=RejectedProducedStructures(source,result,structuralGround,shapes);
                ThrowIfJunctionCanceled();
                PavingProgress(blocked.Count==0?"complete":"structural-rejection-replan",true);
                if(blocked.Count==0){if(optionalCapture!=null)optionalCapture.completed=true;return result;}
                int before=rejected.Count;rejected.UnionWith(blocked);
                if(rejected.Count==before)throw new InvalidOperationException("Unresolved structural paving attribution");
            }
            throw new InvalidOperationException("Structural paving source context exceeds bounded shape budget");
            }
            finally
            {
                activePavingPreparation=previousPreparation;
                try{System.Threading.Volatile.Write(ref currentPavingMemoSummary,new PavingMemoSummary(operationMemo));}
                finally
                {
                    try{operationMemo.Dispose();}
                    finally
                    {
                        activePavingOperationMemo=previousMemo;pavingProgressMap=null;
                        optionalPavingCapture=previousOptionalCapture;
                        optionalCapture?.Publish();
                    }
                }
            }
        }
#if UNITY_EDITOR
        // Serial Editor diagnostics only; null for ordinary planner calls.
        internal static Action<string> JunctionPavingPhaseObserver;
        // Explicit root-only Editor proof; null for every ordinary call.
        internal static Func<PathsD,PathsD,PathsD> JunctionPavingDifferenceProof;
        // Root-only exact original-intersection replay; null in ordinary plans.
        internal static Func<ClipperD,PathsD> JunctionPavingIntersectionProof;
        internal static Action<PathsD,PathsD,PathsD> JunctionPavingIntersectionInputsObserver;
        // Aggregate operation diagnostics only; never times/logs normal calls.
        sealed class JunctionPavingOwnerCosts
        {
            sealed class Cost {internal long ticks,calls,subjectVertices,clipVertices;}
            readonly Dictionary<string,Cost> costs=new Dictionary<string,Cost>(StringComparer.Ordinal);
            readonly PathsD globalUnion;readonly int globalVertices;
            internal JunctionPavingOwnerCosts(PathsD union){globalUnion=union;globalVertices=union.Sum(p=>p.Count);}
            internal long Start()=>System.Diagnostics.Stopwatch.GetTimestamp();
            internal void End(string name,long start,PathsD subject=null,PathsD clip=null)
            {
                long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-start;
                if(!costs.TryGetValue(name,out var cost))costs.Add(name,cost=new Cost());
                cost.ticks+=elapsed;cost.calls++;
                if(subject!=null)foreach(var path in subject)cost.subjectVertices+=path.Count;
                if(clip==globalUnion)cost.clipVertices+=globalVertices;
                else if(clip!=null)foreach(var path in clip)cost.clipVertices+=path.Count;
            }
            internal void Log(PathsD union,PathsD protectedSpace)
            {
                UnityEngine.Debug.Log("PAVING SOURCE COST OWNER operands unionPaths="+union.Count+" unionVertices="+union.Sum(p=>p.Count)+" unionMaxPathVertices="+(union.Count==0?0:union.Max(p=>p.Count))+" protectedPaths="+protectedSpace.Count+" protectedVertices="+protectedSpace.Sum(p=>p.Count));
                foreach(var pair in costs.OrderBy(p=>p.Key,StringComparer.Ordinal))
                {
                    var cost=pair.Value;
                    UnityEngine.Debug.Log("PAVING SOURCE COST OWNER operation="+pair.Key+" calls="+cost.calls+" ms="+(cost.ticks*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" subjectVertices="+cost.subjectVertices+" clipVertices="+cost.clipVertices);
                }
            }
        }
#endif
        // Keeps every global clip vertex and local minimum in original order.
        // Each query owns a fresh engine; only the immutable clip graph is reused.
        sealed class PavingGlobalClipData : IDisposable
        {
            sealed class ReusableClipperD : ClipperD
            {
                internal ReusableClipperD():base(3){}
                internal void AddGlobalClip(ReuseableDataContainer64 data)=>AddReuseableData(data);
            }
#if UNITY_EDITOR
            readonly PathsD proofClips;
#endif
            readonly Lazy<ReuseableDataContainer64> data;
            readonly PathsD runtimeClips,runtimeProtectedPrefix;
            readonly EarthUnscripted.ClipperHelper.RuntimeConfig runtimeConfig;
            readonly EarthUnscripted.ClipperHelper.RuntimeOwnerGroup ownerGroup;
            EarthUnscripted.ClipperHelper.RuntimeScope runtimeScope;
            bool runtimeAttempted,runtimeReported;
            bool denseDisposalFirstRecorded,denseDisposalCompletedRecorded;
            readonly PavingOperationMemo operationMemo;
            PavingOperationMemo.Context differenceMemoContext,intersectionMemoContext;
            bool differenceMemoBound,intersectionMemoBound;
            readonly bool ordinaryClips;
            // A certification domain only: unknown/extreme data takes the full
            // original operation, preserving its conversion/failure behavior.
            static bool Ordinary(PathsD paths)
            {
                if(paths==null)return false;
                foreach(var path in paths)
                {
                    if(path==null)return false;
                    foreach(var p in path)if(double.IsNaN(p.x)||double.IsInfinity(p.x)||double.IsNaN(p.y)||double.IsInfinity(p.y)||Math.Abs(p.x)>1e6||Math.Abs(p.y)>1e6)return false;
                }
                return true;
            }
            internal bool CanSkipUnusedDifference(PathsD subject)=>ordinaryClips&&Ordinary(subject);
            internal void ValidateInputs(PathsD subject)
            {
                var clipper=new ReusableClipperD();
                clipper.AddSubject(subject);clipper.AddGlobalClip(data.Value);
            }
            internal PavingGlobalClipData(PathsD clips,PathsD protectedPrefix):this(clips,protectedPrefix,null){}
            internal PavingGlobalClipData(PathsD clips,PathsD protectedPrefix,EarthUnscripted.ClipperHelper.RuntimeOwnerGroup ownerGroup)
            {
                this.ownerGroup=ownerGroup;ordinaryClips=Ordinary(clips);
                runtimeClips=clips;
                runtimeProtectedPrefix=protectedPrefix;
                operationMemo=PavingMemoForOperation();
                // Captured on main during isolated opt-in admission; no Unity API here.
                runtimeConfig=EarthUnscripted.ClipperHelperAdmission.Config;
#if UNITY_EDITOR
                proofClips=clips;
#endif
                // Defer preparation until after AddSubject, matching Clipper's
                // operand validation order. The per-plan union never changes.
                data=new Lazy<ReuseableDataContainer64>(()=>
                {
                    var prepared=new ReuseableDataContainer64();
                    if(clips!=null)prepared.AddPaths(Clipper.ScalePaths64(clips,1000),PathType.Clip,false);
                    return prepared;
                });
            }
            void EnsureRuntime()
            {
                ThrowIfJunctionCanceled();
                if(runtimeAttempted||runtimeConfig==null)return;
                runtimeAttempted=true;
                string decline;runtimeScope=ownerGroup==null?EarthUnscripted.ClipperHelper.RuntimeFactory.CreateForCore(runtimeConfig,runtimeClips,runtimeProtectedPrefix,out decline):ownerGroup.Create(runtimeConfig,runtimeClips,runtimeProtectedPrefix,out decline);
                if(runtimeScope==null)EarthUnscripted.ClipperHelperAdmission.RecordDecline(decline);
            }
            PavingOperationMemo Memo(bool intersection,PathsD completeClips=null)
            {
                if(operationMemo==null||PavingMemoForOperation()!=operationMemo)return null;
                if(intersection)
                {
                    if(!intersectionMemoBound){intersectionMemoBound=true;intersectionMemoContext=operationMemo.Bind(runtimeProtectedPrefix,true);}
                    // Both the producer's original prefix and the full validated
                    // clip's leading paths must still match every raw bit.
                    if(intersectionMemoContext!=null&&PavingOperationMemo.Matches(runtimeProtectedPrefix,0,intersectionMemoContext.raw)&&
                        PavingOperationMemo.Matches(completeClips,0,intersectionMemoContext.raw,false))return operationMemo;
                }
                else
                {
                    if(!differenceMemoBound){differenceMemoBound=true;differenceMemoContext=operationMemo.Bind(runtimeClips,false);}
                    // Also reject mutation within one core, not just a changed
                    // graph between structural passes. No rounded identity test.
                    if(differenceMemoContext!=null&&PavingOperationMemo.Matches(runtimeClips,0,differenceMemoContext.raw))return operationMemo;
                }
                operationMemo.Decline();return null;
            }
            string HelperMemoProvider()
            {
                if(runtimeScope==null)return null;
                var status=runtimeScope.Status;
                if(status.Failed||status.Canceled||status.State!="active"||!status.PermitHeld||
                    string.IsNullOrEmpty(status.HostIdentity)||string.IsNullOrEmpty(status.HostDllSha256)||
                    string.IsNullOrEmpty(status.RuntimeExecutableSha256)||string.IsNullOrEmpty(status.SourceContextIdentity))return null;
                // Do not hide an already exited child behind a previous result.
                try{if(runtimeScope.Child==null||runtimeScope.Child.OwnedProcessHasExited)return null;}
                catch(InvalidOperationException){return null;}
                return "helper-v4-clipper3-nonzero|"+EarthUnscripted.ClipperHelper.Protocol.Vendor+"|"+
                    status.HostDllSha256+"|"+status.RuntimeExecutableSha256+"|"+status.SourceContextIdentity+"|"+status.HostIdentity;
            }
            internal PathsD Intersection(PathsD subject,PathsD completeClips)
            {
                pavingProgressIntersect++;PavingProgress("obstacle-intersection");
                ThrowIfJunctionCanceled();
                // Preserve original ClipperD(3) subject-first/full-clip validation.
                var clipper=new ClipperD(3);clipper.AddSubject(subject);clipper.AddClip(completeClips);
#if UNITY_EDITOR
                JunctionPavingIntersectionInputsObserver?.Invoke(subject,completeClips,runtimeProtectedPrefix);
                var proof=JunctionPavingIntersectionProof;if(proof!=null)return proof(clipper);
#endif
                EnsureRuntime();
                var memo=Memo(true,completeClips);int suffixStart=intersectionMemoContext?.raw.Count??0;
                PavingOperationMemo.Request pending=null;PathsD cached;
                string helperProvider=memo==null?null:HelperMemoProvider();
                if(memo!=null&&helperProvider!=null)
                {
                    pending=memo.Begin(intersectionMemoContext,helperProvider,subject,completeClips,suffixStart,out cached);
                    if(cached!=null)return cached;
                }
                EarthUnscripted.ClipperHelper.IntersectionResult result;
                if(runtimeScope!=null&&(DenseDiagnosticsEnabled?DenseTryIntersection(runtimeScope,subject,completeClips,out result):runtimeScope.TryIntersection(subject,completeClips,out result)))
                {
                    ThrowIfJunctionCanceled();
                    if(memo!=null)
                    {
                        if(Memo(true,completeClips)==memo)memo.Store(pending,subject,completeClips,suffixStart,result.Paths,result.ExecuteSucceeded);
                        else memo.Abandon(pending);
                    }
                    return result.Paths;
                }
                memo?.Abandon(pending);
                ThrowIfJunctionCanceled();
                memo=Memo(true,completeClips);
                pending=null;
                if(memo!=null)
                {
                    pending=memo.Begin(intersectionMemoContext,"original-mono",subject,completeClips,suffixStart,out cached);
                    if(cached!=null)return cached;
                }
                var solution=new PathsD();bool succeeded=clipper.Execute(ClipType.Intersection,FillRule.NonZero,solution);
                ThrowIfJunctionCanceled();
                if(memo!=null)
                {
                    if(Memo(true,completeClips)==memo)memo.Store(pending,subject,completeClips,suffixStart,solution,succeeded);
                    else memo.Abandon(pending);
                }
                return solution;
            }
            internal PathsD Difference(PathsD subject)
            {
                pavingProgressDiff++;PavingProgress("global-difference");
                ThrowIfJunctionCanceled();
                var solution=new PathsD();var clipper=new ReusableClipperD();
                clipper.AddSubject(subject);
                // Preserve subject-first conversion and the exact lazy global
                // preparation/snapshot point. Attaching prepared private minima
                // only copies records; operand preparation still happens here.
                var preparedGlobal=data.Value;
#if UNITY_EDITOR
                // Explicit reference proofs retain their original invocation
                // order, including attachment before the callback.
                var proof=JunctionPavingDifferenceProof;
                if(proof!=null){clipper.AddGlobalClip(preparedGlobal);return proof(subject,proofClips);}
#endif
                // Defer only private prepared-minima attachment. Keep every
                // helper/memo mutation check and managed fallback unchanged.
                EnsureRuntime();var memo=Memo(false);
                PavingOperationMemo.Request pending=null;PathsD cached;
                if(runtimeConfig!=null)
                {
                    string helperProvider=memo==null?null:HelperMemoProvider();
                    if(memo!=null&&helperProvider!=null)
                    {
                        pending=memo.Begin(differenceMemoContext,helperProvider,subject,null,0,out cached);
                        if(cached!=null)return cached;
                    }
                    PathsD helperSolution;
                    if(runtimeScope!=null&&(DenseDiagnosticsEnabled?DenseTryDifference(runtimeScope,subject,out helperSolution):runtimeScope.TryDifference(subject,out helperSolution)))
                    {
                        // Capture the bool paired with this exact successful
                        // exchange before any other runtime query can occur.
                        bool? helperSucceeded=runtimeScope.Status.LastExecuteSucceeded;
                        ThrowIfJunctionCanceled();
                        if(memo!=null)
                        {
                            if(helperSucceeded.HasValue&&Memo(false)==memo)memo.Store(pending,subject,null,0,helperSolution,helperSucceeded.Value);
                            else memo.Abandon(pending);
                        }
                        return helperSolution;
                    }
                }
                memo?.Abandon(pending);
                // Missing/ineligible/failed helper uses the same subject-first
                // fresh engine and the global snapshot prepared before admission.
                ThrowIfJunctionCanceled();
                memo=Memo(false);
                pending=null;
                if(memo!=null)
                {
                    pending=memo.Begin(differenceMemoContext,"original-mono",subject,null,0,out cached);
                    if(cached!=null)return cached;
                }
                clipper.AddGlobalClip(preparedGlobal);
                // Attachment moved below the earlier cancellation boundary;
                // do not enter Execute after shutdown arrived during its copy.
                ThrowIfJunctionCanceled();
                bool succeeded=clipper.Execute(ClipType.Difference,FillRule.NonZero,solution);
                ThrowIfJunctionCanceled();
                if(memo!=null)
                {
                    if(Memo(false)==memo)memo.Store(pending,subject,null,0,solution,succeeded);
                    else memo.Abandon(pending);
                }
                return solution;
            }
            public void Dispose()
            {
                if(runtimeScope==null)return;
                try{runtimeScope.Dispose();}
                finally
                {
                    // Preserve original RecordStatus/once flag behavior, including
                    // its exceptions, independently of best-effort attribution.
                    try{if(!runtimeReported){runtimeReported=true;EarthUnscripted.ClipperHelperAdmission.RecordStatus(runtimeScope.Status);}}
                    finally{if(DenseDiagnosticsEnabled)DenseDisposalAttempt(runtimeScope,ref denseDisposalFirstRecorded,ref denseDisposalCompletedRecorded);}
                }
            }
        }
        internal sealed class PavingPreparation
        {
            internal Map source;
            internal PathsD union,protectedSpace,islands;
            internal Dictionary<Feature,PathsD> ribbonOwners;
            internal PavingBoundsIndex<PavingObstacleClip> barrierIndex,pathIndex,buildingIndex;
            internal PavingBoundsIndex<PavingVerticalObstacle> furnitureIndex;
            internal PavingBoundsIndex<Feature> roadIndex;
            internal PavingOwnership[] owners;
        }
        [ThreadStatic] static PavingPreparation activePavingPreparation;
        [ThreadStatic] static Rect? activePavingRegion;
        internal static long Full33PreparationCalls,Full33CoreCalls;
        static PavingPreparation BuildPavingPreparation(Map source)
        {
            System.Threading.Interlocked.Increment(ref Full33PreparationCalls);
            // A cache miss plans paving before ordinary spatial indexing.
            // Refine here as well so both paths use the same exact taper rows.
            var roads=source.features.Where(f=>f.category=="road"&&!f.bridge&&!f.tunnel&&f.layer==0&&(string.IsNullOrEmpty(f.level)||f.level=="0")).ToArray();
            bool bounded=source.coreMaxX>source.coreMinX&&source.coreMaxZ>source.coreMinZ;
            float west=source.coreMinX-128,east=source.coreMaxX+128,south=source.coreMinZ-128,north=source.coreMaxZ+128;
            bool Near(Vector3 a,Vector3 b)=>!bounded||Mathf.Max(a.x,b.x)>=west&&Mathf.Min(a.x,b.x)<=east&&Mathf.Max(a.z,b.z)>=south&&Mathf.Min(a.z,b.z)<=north;
            var roadBounds=roads.Select(f=>(f,minX:f.points.Min(p=>p.x)-f.width*.5f-1,maxX:f.points.Max(p=>p.x)+f.width*.5f+1,minZ:f.points.Min(p=>p.z)-f.width*.5f-1,maxZ:f.points.Max(p=>p.z)+f.width*.5f+1)).ToArray();
            var ribbons=new PathsD();var ribbonOwners=new Dictionary<Feature,PathsD>();var nodes=new Dictionary<string,List<(Feature f,int i)>>();
            if(DenseDiagnosticsEnabled)DenseStage("START ribbon-construction");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START ribbon-construction");
#endif
            foreach(var f in roads)
            {
                int ribbonStart=ribbons.Count;
                for(int i=1;i<f.points.Length;i++)
                {
                    if(!Near(f.points[i-1],f.points[i]))continue;
                    if(LaneProfile.Has(f))
                    {var first=LaneProfile.At(f,f.points[i-1]);var last=LaneProfile.At(f,f.points[i]);ribbons.Add(Positive(new[]{f.points[i-1]+Join(f.points,i-1)*first.PavedLeft,f.points[i]+Join(f.points,i)*last.PavedLeft,f.points[i]+Join(f.points,i)*last.PavedRight,f.points[i-1]+Join(f.points,i-1)*first.PavedRight}));}
                    else
                    {var a=f.points[i-1]+Join(f.points,i-1)*f.roadCentreOffset;var b=f.points[i]+Join(f.points,i)*f.roadCentreOffset;float half=f.width*.5f;
                    ribbons.Add(Positive(new[]{a-Join(f.points,i-1)*half,b-Join(f.points,i)*half,b+Join(f.points,i)*half,a+Join(f.points,i-1)*half}));}
                }
                ribbonOwners[f]=new PathsD(ribbons.Skip(ribbonStart));
                for(int i=0;i<(f.sourceNodeIds?.Length??0);i++)if(Near(f.points[i],f.points[i])&&f.sourceNodeIds[i].StartsWith("osm:",StringComparison.Ordinal))
                {if(!nodes.TryGetValue(f.sourceNodeIds[i],out var list))nodes[f.sourceNodeIds[i]]=list=new List<(Feature,int)>();list.Add((f,i));}
            }
            if(DenseDiagnosticsEnabled)DenseStage("END ribbon-construction");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END ribbon-construction");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START barrier-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START barrier-index");
#endif
            // Cache each barrier segment once, inflating only when a nonempty
            // subject queries it. Raw full bounds retain the .37 m allowance
            // for the .35 m round offset and hundredth-metre rounding.
            // Keep the same layer/height/width predicates and segment order.
            var barrierClips=new List<PavingObstacleClip>();
            foreach(var barrier in source.mappedBarriers??Array.Empty<MappedBarrier>())
            {
                if(barrier==null){barrierClips.Add(new PavingObstacleClip());continue;}
                if(barrier.layer!=0||barrier.points==null||barrier.points.Length<2||barrier.height<=0||barrier.width<=0)continue;
                float half=Mathf.Max(.055f,barrier.width*.5f+.018f);
                for(int k=1;k<barrier.points.Length;k++)barrierClips.Add(new PavingObstacleClip{footprint=new PathsD{Positive(new[]{barrier.points[k-1]-Join(barrier.points,k-1)*half,barrier.points[k]-Join(barrier.points,k)*half,barrier.points[k]+Join(barrier.points,k)*half,barrier.points[k-1]+Join(barrier.points,k-1)*half})}});
            }
            var barrierIndex=new PavingBoundsIndex<PavingObstacleClip>(barrierClips,clip=>clip.footprint);
            if(DenseDiagnosticsEnabled)DenseStage("END barrier-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END barrier-index");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START furniture-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START furniture-index");
#endif
            var furnitureIndex=new PavingBoundsIndex<PavingVerticalObstacle>(RailwayPavingObstacles(source),clip=>clip.footprint);
            if(DenseDiagnosticsEnabled)DenseStage("END furniture-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END furniture-index");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START ground-path-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START ground-path-index");
#endif
            var pathIndex=new PavingBoundsIndex<PavingObstacleClip>(GroundPathObstacles(source),clip=>clip.footprint);
            if(DenseDiagnosticsEnabled)DenseStage("END ground-path-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END ground-path-index");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START road-building-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START road-building-index");
#endif
            var roadIndex=new PavingBoundsIndex<Feature>(roads,road=>ribbonOwners[road]);
            var buildingIndex=new PavingBoundsIndex<PavingObstacleClip>((source.buildings??Array.Empty<Building>()).Where(h=>h==null||h.points==null||h.points.Length>=3).Select(h=>new PavingObstacleClip{footprint=h==null||h.points==null?null:new PathsD{Positive(h.points)}}),h=>h.footprint);
            if(DenseDiagnosticsEnabled)DenseStage("END road-building-index");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END road-building-index");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START global-road-union");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START global-road-union");
#endif
            var union=Clipper.Union(ribbons,new PathsD(),FillRule.NonZero,3);var protectedSpace=new PathsD();var islands=new PathsD();
            if(DenseDiagnosticsEnabled)DenseStage("END global-road-union");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END global-road-union");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START protected-islands");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START protected-islands");
#endif
            foreach(var hole in union.Where(p=>Clipper.Area(p)<-.15))
            {
                var positive=new PathD(hole);positive.Reverse();double area=Clipper.Area(positive);protectedSpace.Add(positive);
                // Roundabout centres, large landscaped islands and enclosed blocks
                // stay intact. Small pockets between split one-way arms become
                // raised paved refuges with their exact original footprint.
                var boundary=positive[0];var adjacent=roadBounds.Where(b=>boundary.x>=b.minX&&boundary.x<=b.maxX&&boundary.y>=b.minZ&&boundary.y<=b.maxZ).Select(b=>b.f).Where(f=>LineDistance(f,boundary)<=f.width*.5f+1).ToArray();
                if(area<=150&&!adjacent.Any(f=>f.roundabout)&&adjacent.Where(f=>f.oneway).Select(f=>f.sourceId).Distinct().Count()>=2)islands.Add(positive);
            }
            if(DenseDiagnosticsEnabled)DenseStage("END protected-islands");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END protected-islands");
#endif
            return new PavingPreparation{source=source,union=union,protectedSpace=protectedSpace,islands=islands,
                ribbonOwners=ribbonOwners,barrierIndex=barrierIndex,pathIndex=pathIndex,buildingIndex=buildingIndex,
                furnitureIndex=furnitureIndex,roadIndex=roadIndex,owners=PavingOwners(source)};
        }
        static List<PavingPatch> PlanJunctionPavingCore(Map source,HashSet<string> rejected,out List<StructuralShapeClaim> structuralShapes)
        {
            System.Threading.Interlocked.Increment(ref Full33CoreCalls);
            var shapeClaims=new List<StructuralShapeClaim>();structuralShapes=shapeClaims;
            var preparation=activePavingPreparation??BuildPavingPreparation(source);
            var ribbonOwners=preparation.ribbonOwners;var barrierIndex=preparation.barrierIndex;
            var pathIndex=preparation.pathIndex;var buildingIndex=preparation.buildingIndex;
            var furnitureIndex=preparation.furnitureIndex;var roadIndex=preparation.roadIndex;
            var union=preparation.union;var protectedSpace=preparation.protectedSpace;var islands=preparation.islands;
            var region=activePavingRegion;
            float halo=RegionalJunctionHalo(source);
            bool Near(Vector3 a,Vector3 b)=>region.HasValue?
                Mathf.Max(a.x,b.x)>=region.Value.xMin-halo&&Mathf.Min(a.x,b.x)<=region.Value.xMax+halo&&Mathf.Max(a.z,b.z)>=region.Value.yMin-halo&&Mathf.Min(a.z,b.z)<=region.Value.yMax+halo:
                source.coreMaxX<=source.coreMinX||source.coreMaxZ<=source.coreMinZ||
                Mathf.Max(a.x,b.x)>=source.coreMinX-128&&Mathf.Min(a.x,b.x)<=source.coreMaxX+128&&Mathf.Max(a.z,b.z)>=source.coreMinZ-128&&Mathf.Min(a.z,b.z)<=source.coreMaxZ+128;
            if(region.HasValue)
            {
                var r=region.Value;var box=new PathsD{new PathD{new PointD(r.xMin-halo*2,r.yMin-halo*2),new PointD(r.xMax+halo*2,r.yMin-halo*2),new PointD(r.xMax+halo*2,r.yMax+halo*2),new PointD(r.xMin-halo*2,r.yMax+halo*2)}};
                union=Clipper.Intersect(union,box,FillRule.NonZero,3);
                protectedSpace=Clipper.Intersect(protectedSpace,box,FillRule.NonZero,3);
                islands=Clipper.Intersect(islands,box,FillRule.NonZero,3);
            }
            using var globalClipData=new PavingGlobalClipData(union,protectedSpace);
            var mouths=new PathsD();var claims=new List<(PavingOwnership owner,PathsD paths)>();
            if(DenseDiagnosticsEnabled)DenseStage("START owner-plan-nodes");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START owner-plan-nodes");
#endif
#if UNITY_EDITOR
            var ownerCosts=JunctionPavingPhaseObserver==null?null:new JunctionPavingOwnerCosts(union);
            long ownerEnumerationStart=ownerCosts?.Start()??0;
#endif
            var pavingOwners=region.HasValue?preparation.owners.Where(o=>o.entries.Any(e=>Near(e.f.points[e.i],e.f.points[e.i]))).ToArray():preparation.owners;
#if UNITY_EDITOR
            ownerCosts?.End("owner-enumeration",ownerEnumerationStart);
#endif
            JunctionOwnerResult BuildOwner(int ownerIndex,PavingGlobalClipData ownerClipData,bool parallel)
            {
                var owner=pavingOwners[ownerIndex];
#if UNITY_EDITOR
                // Existing per-operation Editor recorder is serial-owned. The
                // parallel path reports lane/critical-path time separately.
                var costs=parallel?null:ownerCosts;
#endif
                if(!owner.entries.Any(e=>Near(e.f.points[e.i],e.f.points[e.i])))return null;
                var entries=owner.entries;var ownedMouths=new PathsD();
                var ownerShapes=new List<StructuralShapeClaim>();
                PlanNode();
                return new JunctionOwnerResult(owner,ownedMouths,ownerShapes);
                void PlanNode()
            {
                if(entries.Select(e=>e.f.sourceId).Distinct().Count()<2)return;
#if UNITY_EDITOR
                long hullConstructionStart=costs?.Start()??0;
#endif
                var points=new List<Vector3>();
                foreach(var e in entries)
                {
                    var f=e.f;int i=e.i;float reach=Mathf.Clamp(f.width*.5f,2,7);
                    var anchor=f.points[i]+Join(f.points,i)*LaneProfile.CentreAt(f,f.points[i]);float mouthWidth=LaneProfile.WidthAt(f,f.points[i]);points.Add(anchor-Join(f.points,i)*mouthWidth*.5f);points.Add(anchor+Join(f.points,i)*mouthWidth*.5f);
                    foreach(int sign in new[]{-1,1})
                    {
                        int j=i+sign;if(j<0||j>=f.points.Length)continue;float remaining=reach;var a=f.points[i];var target=a;
                        for(;j>=0&&j<f.points.Length;j+=sign){var b=f.points[j];float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;if(length>=remaining){target=Vector3.Lerp(a,b,remaining/Mathf.Max(.001f,length));break;}remaining-=length;target=b;a=b;}
                        var direction=Vector3.ProjectOnPlane(target-f.points[i],Vector3.up).normalized;var side=new Vector3(direction.z,0,-direction.x)*sign;float width=LaneProfile.WidthAt(f,target);target+=side*LaneProfile.CentreAt(f,target);
                        points.Add(target-side*width*.5f);points.Add(target+side*width*.5f);
                    }
                }
                if(points.Count>=3)
                {
                    var hull=new PathsD{Hull(points)};
#if UNITY_EDITOR
                    costs?.End("hull-construction",hullConstructionStart,hull);
                    long hullDifferenceStart=costs?.Start()??0;
#endif
                    // With no possible path or furniture blocker, addedHull is
                    // predicate-only and cannot affect acceptance of ORIGINAL hull.
                    // Still ingest subject then all global clips before bypassing
                    // Execute. Unknown/extreme inputs retain the full old path.
                    bool hullDifferenceUnused=pathIndex.IsEmpty&&furnitureIndex.IsEmpty&&ownerClipData.CanSkipUnusedDifference(hull);
                    PathsD addedHull;
                    if(hullDifferenceUnused){ownerClipData.ValidateInputs(hull);addedHull=new PathsD();}
                    else addedHull=ownerClipData.Difference(hull);
#if UNITY_EDITOR
                    costs?.End(hullDifferenceUnused?"hull-empty-obstacle-validation":"hull-global-difference",hullDifferenceStart,hull,union);
                    long hullObstaclesStart=costs?.Start()??0;
#endif
                    var produced=new PathsD(pathIndex.Query(addedHull,.002).SelectMany(p=>p.footprint));
                    foreach(var furniture in furnitureIndex.Query(addedHull,.002))if(FurnitureAtPaving(furniture,owner))produced.AddRange(furniture.footprint);
#if UNITY_EDITOR
                    costs?.End("hull-obstacle-collection",hullObstaclesStart,addedHull,produced);
                    long hullIntersectionStart=costs?.Start()??0;
#endif
                    // Omit the whole legacy hull when it would intrude on a
                    // legitimate produced surface; accepted smooth circles
                    // below remain independently eligible.
                    if(!rejected.Contains(owner.CacheIndex+":hull")&&!Clipper.Intersect(addedHull,produced,FillRule.NonZero,3).Any(p=>Math.Abs(Clipper.Area(p))>.000001)){ownedMouths.AddRange(hull);ownerShapes.Add(new StructuralShapeClaim{owner=owner,shape=hull,key=owner.CacheIndex+":hull"});}
#if UNITY_EDITOR
                    costs?.End("hull-rejection-and-intersection",hullIntersectionStart,addedHull,produced);
#endif
                }
                // RefineFeature already places every profile knot in the source
                // polyline. Each facing paved edge can therefore be followed as
                // its own finite tangent line through a constant OR linear taper,
                // stopping before a bend or a change of either edge derivative.
                // Private cold benchmark diagnostic: hull admission above remains intact.
                // Only the smooth corner arm/radius candidate additions are omitted.
                if(!source.smoothJunctionFlaresEnabled||EarthUnscripted.BenchmarkDrives.DiagnosticDisableSmoothJunctionFlares||entries.Any(e=>e.f.roundabout))return;
                PlanOptionalFlares();
            }
            void PlanOptionalFlares()
                {
                PavingProgress("optional-junction-flares");
                long optionalStart=optionalPavingCapture?.BeginFlareNode()??0;
                try
                {
#if UNITY_EDITOR
                long armConstructionStart=costs?.Start()??0;
#endif
                bool incompleteArms=false;
                var origin=entries[0].f.points[entries[0].i];
                var arms=new List<(Vector3 direction,Vector2 leftPoint,Vector2 rightPoint,Vector2 leftDirection,Vector2 rightDirection,float leftLength,float rightLength,float width)>();
                foreach(var e in entries)foreach(int sign in new[]{-1,1})
                {
                    int j=e.i+sign;if(j<0||j>=e.f.points.Length)continue;
                    var direction=Vector3.ProjectOnPlane(e.f.points[j]-e.f.points[e.i],Vector3.up).normalized;
                    if(direction.sqrMagnitude<.5f)continue;
                    var centreDirection=new Vector2(direction.x,direction.z);var normal=new Vector2(-direction.z,direction.x);
                    (float left,float right) Edges(Vector3 point)
                    {
                        float left=e.f.roadCentreOffset-e.f.width*.5f,right=e.f.roadCentreOffset+e.f.width*.5f;
                        if(LaneProfile.Has(e.f)){var section=LaneProfile.At(e.f,point);left=section.PavedLeft;right=section.PavedRight;}
                        return sign>0?(-left,right):(right,-left);
                    }
                    var edges=Edges(e.f.points[e.i]);
                    var anchor=e.f.points[e.i]-origin;var offset=new Vector2(anchor.x,anchor.z);
                    var leftPoint=offset+normal*edges.left;var rightPoint=offset-normal*edges.right;
                    var leftDirection=new Vector2();var rightDirection=new Vector2();float leftLength=0,rightLength=0,sourceLength=0;
                    var previousLeft=leftPoint;var previousRight=rightPoint;var previous=e.f.points[e.i];
                    for(;j>=0&&j<e.f.points.Length;j+=sign)
                    {
                        var delta=Vector3.ProjectOnPlane(e.f.points[j]-previous,Vector3.up);if(delta.sqrMagnitude<.000001f)continue;
                        if(Vector3.Dot(delta.normalized,direction)<.99999f)break;
                        float segmentLength=delta.magnitude;var next=e.f.points[j];
                        if(sourceLength+segmentLength>35){next=Vector3.Lerp(previous,next,(35-sourceLength)/segmentLength);segmentLength=35-sourceLength;}
                        var section=Edges(next);var local=next-origin;var centre=new Vector2(local.x,local.z);
                        var nextLeft=centre+normal*section.left;var nextRight=centre-normal*section.right;
                        var dl=nextLeft-previousLeft;var dr=nextRight-previousRight;
                        if(dl.magnitude<.00001f||dr.magnitude<.00001f)break;
                        var ld=dl*(1/dl.magnitude);var rd=dr*(1/dr.magnitude);
                        if(sourceLength==0){leftDirection=ld;rightDirection=rd;}
                        else if(Vector2.Dot(ld,leftDirection)<.99999f||Vector2.Dot(rd,rightDirection)<.99999f)break;
                        leftLength+=dl.magnitude;rightLength+=dr.magnitude;sourceLength+=segmentLength;
                        previous=next;previousLeft=nextLeft;previousRight=nextRight;if(sourceLength>=35)break;
                    }
                    if(leftLength<=.5f||rightLength<=.5f){incompleteArms=true;continue;}
                    // Coincident centre arms use their actual outer envelope,
                    // never an invented traffic lane. Each side retains its own
                    // real edge tangent/reach when an asymmetric member is wider.
                    int duplicate=arms.FindIndex(a=>Vector3.Dot(a.direction,direction)>.99999f);
                    var arm=(direction,leftPoint,rightPoint,leftDirection,rightDirection,leftLength,rightLength,width:edges.left+edges.right);
                    if(duplicate<0)arms.Add(arm);
                    else
                    {
                        var old=arms[duplicate];
                        if(Vector2.Dot(leftPoint-old.leftPoint,normal)>0){old.leftPoint=leftPoint;old.leftDirection=leftDirection;old.leftLength=leftLength;}
                        if(Vector2.Dot(rightPoint-old.rightPoint,normal)<0){old.rightPoint=rightPoint;old.rightDirection=rightDirection;old.rightLength=rightLength;}
                        old.width=Mathf.Max(old.width,arm.width);arms[duplicate]=old;
                    }
                }
                // Omitting a source arm from angular ordering can join two
                // non-adjacent arms across that corridor. Preserve the whole node.
#if UNITY_EDITOR
                costs?.End("arm-construction",armConstructionStart);
#endif
                if(incompleteArms)return;
                arms=arms.OrderBy(a=>Mathf.Atan2(a.direction.z,a.direction.x)).ToList();
                for(int n=0;n<arms.Count;n++)
                {
                    if(rejected.Contains(owner.CacheIndex+":corner:"+n))continue;
                    if(optionalPavingCapture!=null)optionalPavingCapture.corners++;
                    var first=arms[n];var second=arms[(n+1)%arms.Count];
                    var u=first.leftDirection;var v=second.rightDirection;
                    float angle=Mathf.Repeat(Mathf.Atan2(v.y,v.x)-Mathf.Atan2(u.y,u.x),2*Mathf.PI);
                    if(angle<.26f||angle>Mathf.PI-.15f)continue;
                    var nu=new Vector2(-u.y,u.x);var nv=new Vector2(-v.y,v.x);
                    float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
                    // The gap is LEFT of the first outward arm and RIGHT of
                    // the second. Opposite signed normals are essential: using
                    // +nv on both lines produces a non-tangent wrong-side wedge.
                    var p1=first.leftPoint;var p2=second.rightPoint;float cross=Cross(u,v);if(Mathf.Abs(cross)<.001f)continue;
                    var corner=p1+u*(Cross(p2-p1,v)/cross);
                    float firstCorner=Vector2.Dot(corner-p1,u),secondCorner=Vector2.Dot(corner-p2,v);
                    float radius=Mathf.Clamp(Mathf.Min(first.width,second.width)*.75f,3,8);
                    float available=Mathf.Min(first.leftLength-firstCorner,second.rightLength-secondCorner)-.5f;
                    radius=Mathf.Min(radius,Mathf.Max(0,available)*Mathf.Tan(angle*.5f));if(radius<.75f)continue;
                    // Reject/reduce a complete smooth circle against obstacles;
                    // do not notch its outer arc around a building or island.
                    var members=new HashSet<string>(entries.Select(e=>e.f.sourceId));
                    for(int attempt=0;attempt<9&&radius>=.75f;attempt++,radius*=.75f)
                    {
                        if(optionalPavingCapture!=null)optionalPavingCapture.radiusAttempts++;
#if UNITY_EDITOR
                        long radiusConstructionStart=costs?.Start()??0;
#endif
                        var c1=p1+nu*radius;var c2=p2-nv*radius;var centre=c1+u*(Cross(c2-c1,v)/cross);var tangent=centre-nu*radius;
                        var secondTangent=centre+nv*radius;
                        float firstStation=Vector2.Dot(tangent-p1,u),secondStation=Vector2.Dot(secondTangent-p2,v);
#if UNITY_EDITOR
                        costs?.End("radius-placement",radiusConstructionStart);
                        long radiusContourStart=costs?.Start()??0;
#endif
                        if(firstStation<0||firstStation>first.leftLength||secondStation<0||secondStation>second.rightLength)continue;
                        float start=Mathf.Atan2(tangent.y-centre.y,tangent.x-centre.x);int count=Mathf.Max(2,Mathf.CeilToInt((Mathf.PI-angle)*radius/.20f));
                        var fillet=new List<Vector3>{origin+new Vector3(corner.x,0,corner.y)};
                        for(int k=0;k<=count;k++){float a=start-(Mathf.PI-angle)*k/count;var point=centre+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius;fillet.Add(origin+new Vector3(point.x,0,point.y));}
                        var candidate=new PathsD{Positive(fillet)};
#if UNITY_EDITOR
                        costs?.End("radius-contour",radiusContourStart,candidate);
                        long radiusDifferenceStart=costs?.Start()??0;
#endif
                        var added=ownerClipData.Difference(candidate);
#if UNITY_EDITOR
                        costs?.End("radius-global-difference",radiusDifferenceStart,candidate,union);
                        long radiusObstaclesStart=costs?.Start()??0;
#endif
                        var obstacles=new PathsD(protectedSpace);
                        // Clipper's millimetre rounding can move either boundary
                        // by half a unit; retain a conservative two-unit pad.
                        foreach(var road in roadIndex.Query(added,.002))if(!members.Contains(road.sourceId))obstacles.AddRange(ribbonOwners[road]);
                        foreach(var barrier in barrierIndex.Query(added,.372))obstacles.AddRange(barrier.Inflated);
                        foreach(var furniture in furnitureIndex.Query(added,.002))if(FurnitureAtPaving(furniture,owner))obstacles.AddRange(furniture.footprint);
                        foreach(var path in pathIndex.Query(added,.002))obstacles.AddRange(path.footprint);
                        foreach(var house in buildingIndex.Query(added,.37))obstacles.AddRange(house.Inflated);
#if UNITY_EDITOR
                        costs?.End("radius-obstacle-collection",radiusObstaclesStart,added,obstacles);
                        long radiusIntersectionStart=costs?.Start()??0;
#endif
#if UNITY_EDITOR
                        bool radiusBlocked=ownerClipData.Intersection(added,obstacles).Any(p=>Math.Abs(Clipper.Area(p))>.000001);
                        costs?.End("radius-obstacle-intersection",radiusIntersectionStart,added,obstacles);
                        if(radiusBlocked)continue;
#else
                        if(ownerClipData.Intersection(added,obstacles).Any(p=>Math.Abs(Clipper.Area(p))>.000001))continue;
#endif
                        ownedMouths.AddRange(candidate);ownerShapes.Add(new StructuralShapeClaim{owner=owner,shape=candidate,key=owner.CacheIndex+":corner:"+n});
                        if(optionalPavingCapture!=null)optionalPavingCapture.acceptedFlares++;
                        break;
                    }
                }
                }
                finally{optionalPavingCapture?.EndFlareNode(optionalStart);}
                }
            }
            var preparedOwners=PrepareOwnersInParallel(source,pavingOwners,union,protectedSpace,
                (i,clips)=>BuildOwner(i,clips,true));
            if(preparedOwners==null)
            {
                for(int i=0;i<pavingOwners.Length;i++)
                {
                    ThrowIfJunctionCanceled();
                    pavingProgressOwner++;PavingProgress("owner-planning");
                    var prepared=BuildOwner(i,globalClipData,false);
                    if(prepared!=null){claims.Add((prepared.owner,prepared.paths));shapeClaims.AddRange(prepared.shapes);}
                }
            }
            else
            {
                // Only this coordinator mutates global mouths/claims. Keep the
                // original source-owner and shape order, regardless of completion.
                ThrowIfJunctionCanceled();
                foreach(var prepared in preparedOwners)if(prepared!=null)
                {claims.Add((prepared.owner,prepared.paths));shapeClaims.AddRange(prepared.shapes);}
            }
            if(DenseDiagnosticsEnabled)DenseStage("END owner-plan-nodes");
#if UNITY_EDITOR
            ownerCosts?.Log(union,protectedSpace);
            JunctionPavingPhaseObserver?.Invoke("END owner-plan-nodes");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START mouth-union");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START mouth-union");
#endif
            foreach(var claim in claims)mouths.AddRange(claim.paths);
            var mouthUnion=Clipper.Union(mouths,new PathsD(),FillRule.NonZero,3);
            if(DenseDiagnosticsEnabled)DenseStage("END mouth-union");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END mouth-union");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START uncovered");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START uncovered");
#endif
            var uncovered=globalClipData.Difference(mouthUnion);
            if(DenseDiagnosticsEnabled)DenseStage("END uncovered");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END uncovered");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START infill");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START infill");
#endif
            var blocked=new PathsD(protectedSpace);
            // Preserve the .35m round offset, including the default hundredth-
            // metre input/output rounding, before deciding a footprint is far.
            foreach(var house in buildingIndex.Query(uncovered,.37))blocked.AddRange(house.Inflated);
            var infill=Clipper.Difference(uncovered,blocked,FillRule.NonZero,3);
            if(DenseDiagnosticsEnabled)DenseStage("END infill");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END infill");
#endif
            var result=new List<PavingPatch>();
            void Add(PathsD contours,bool island,PavingOwnership owner=null)
{
    foreach(var group in GroupJunctionPavingContours(contours))
    {
        var triangles=PavingTriangles(group);
        foreach(var triangle in triangles)if(Math.Abs(Clipper.Area(triangle))>.0001)
        {
            var canonical=new PathD(triangle.Select(v=>new PointD((float)v.x,(float)v.y)));
            if(Math.Abs(Clipper.Area(canonical))>.0001)
                result.Add(new PavingPatch{outline=canonical,sourceOutline=new PathD(triangle),triangles=new PathsD{canonical},island=island,Ownership=owner});
        }
    }
}
            // Partition the actual final infill by its generating node. A
            // triangle never acquires all nearby source IDs from a global union.
            if(DenseDiagnosticsEnabled)DenseStage("START claim-ownership-partition");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START claim-ownership-partition");
#endif
            var remaining=infill;
            foreach(var claim in claims)
            {
                var owned=Clipper.Intersect(remaining,Clipper.Union(claim.paths,new PathsD(),FillRule.NonZero,3),FillRule.NonZero,3);
                var constraints=new PathsD();
                foreach(var road in roadIndex.Query(owned,.002))if(!claim.owner.Supports(road.sourceId,road.layer,road.bridge,road.tunnel))constraints.AddRange(ribbonOwners[road]);
                foreach(var barrier in barrierIndex.Query(owned,.372))constraints.AddRange(barrier.Inflated);
                foreach(var furniture in furnitureIndex.Query(owned,.002))if(FurnitureAtPaving(furniture,claim.owner))constraints.AddRange(furniture.footprint);
                foreach(var path in pathIndex.Query(owned,.002))constraints.AddRange(path.footprint);
                owned=Clipper.Difference(owned,constraints,FillRule.NonZero,3);
                Add(owned,false,claim.owner);remaining=Clipper.Difference(remaining,owned,FillRule.NonZero,3);
            }
            if(DenseDiagnosticsEnabled)DenseStage("END claim-ownership-partition");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END claim-ownership-partition");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START island-triangulation");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START island-triangulation");
#endif
            Add(Clipper.Difference(islands,new PathsD(buildingIndex.Query(islands,.001).SelectMany(h=>h.footprint)),FillRule.NonZero,3),true);
            if(DenseDiagnosticsEnabled)DenseStage("END island-triangulation");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END island-triangulation");
#endif
            // Edge provenance belongs to the full final same-level asphalt
            // union, not triangle or chunk caps. Classify before chunk clipping.
            if(DenseDiagnosticsEnabled)DenseStage("START asphalt-union");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START asphalt-union");
#endif
            var asphalt=Clipper.Union(union,new PathsD(result.Where(p=>!p.island).Select(p=>p.outline)),FillRule.NonZero,3);
            if(DenseDiagnosticsEnabled)DenseStage("END asphalt-union");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END asphalt-union");
#endif
            if(DenseDiagnosticsEnabled)DenseStage("START perimeter");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("START perimeter");
#endif
            var boundaryEdges=new List<(PointD a,PointD b)>();var boundaryCells=new Dictionary<Vector2Int,List<int>>();
            foreach(var ring in asphalt)for(int i=0;i<ring.Count;i++)
            {
                var a=ring[i];var b=ring[(i+1)%ring.Count];int index=boundaryEdges.Count;boundaryEdges.Add((a,b));
                for(int z=Mathf.FloorToInt((float)(Math.Min(a.y,b.y)-.002)/ChunkSize);z<=Mathf.FloorToInt((float)(Math.Max(a.y,b.y)+.002)/ChunkSize);z++)
                for(int x=Mathf.FloorToInt((float)(Math.Min(a.x,b.x)-.002)/ChunkSize);x<=Mathf.FloorToInt((float)(Math.Max(a.x,b.x)+.002)/ChunkSize);x++)
                {var key=new Vector2Int(x,z);if(!boundaryCells.TryGetValue(key,out var list))boundaryCells[key]=list=new List<int>();list.Add(index);}
            }
            bool OnPhysicalPerimeter(PointD a,PointD b)
            {
                double dx=b.x-a.x,dz=b.y-a.y,square=dx*dx+dz*dz;if(square<1e-12)return false;
                double length=Math.Sqrt(square),epsilon=.0015/length;
                var intervals=new List<(double start,double end)>();
                var candidates=new HashSet<int>();
                for(int z=Mathf.FloorToInt((float)(Math.Min(a.y,b.y)-.002)/ChunkSize);z<=Mathf.FloorToInt((float)(Math.Max(a.y,b.y)+.002)/ChunkSize);z++)
                for(int x=Mathf.FloorToInt((float)(Math.Min(a.x,b.x)-.002)/ChunkSize);x<=Mathf.FloorToInt((float)(Math.Max(a.x,b.x)+.002)/ChunkSize);x++)
                if(boundaryCells.TryGetValue(new Vector2Int(x,z),out var list))foreach(int index in list)candidates.Add(index);
                foreach(int index in candidates)
                {
                    var c=boundaryEdges[index].a;var d=boundaryEdges[index].b;
                    // Planner clipping is at 1 mm. Both entire endpoints must
                    // lie on this edge's supporting line, not a midpoint probe
                    // that could skip a thin island or a short source boundary.
                    if(Math.Abs(dx*(c.y-a.y)-dz*(c.x-a.x))/length>.0015||Math.Abs(dx*(d.y-a.y)-dz*(d.x-a.x))/length>.0015)continue;
                    double first=((c.x-a.x)*dx+(c.y-a.y)*dz)/square,last=((d.x-a.x)*dx+(d.y-a.y)*dz)/square;
                    double low=Math.Max(0,Math.Min(first,last)),high=Math.Min(1,Math.Max(first,last));
                    if(high>low)intervals.Add((low,high));
                }
                double covered=0;
                foreach(var interval in intervals.OrderBy(v=>v.start))
                {if(interval.start>covered+epsilon)return false;covered=Math.Max(covered,interval.end);if(covered>=1-epsilon)return true;}
                return false;
            }
            foreach(var patch in result.Where(p=>!p.island))
            {
                patch.edgeKinds=new PavingEdgeKind[3];
                for(int i=0;i<3;i++)if(OnPhysicalPerimeter(patch.outline[i],patch.outline[(i+1)%3]))patch.edgeKinds[i]=PavingEdgeKind.PhysicalPerimeter;
            }
            if(DenseDiagnosticsEnabled)DenseStage("END perimeter");
#if UNITY_EDITOR
            JunctionPavingPhaseObserver?.Invoke("END perimeter");
#endif
            return result;
        }
        [Serializable] internal sealed class PavingCacheMember
        {public string node,feature,source;public int index;public Vector3 anchor;}
        [Serializable] internal sealed class PavingCacheMetadata
        {public int version=2;public string[] nodes;public PavingCacheMember[] members;public int[] triangleOwners,edgeKinds;}
        static PavingCacheMetadata PavingMetadata(PavingOwnership[] owners,int[] triangleOwners)
        {
            return new PavingCacheMetadata{nodes=owners.Select(o=>o.NodeId).ToArray(),
                members=owners.SelectMany(o=>o.entries.Select(e=>new PavingCacheMember{node=o.NodeId,feature=e.f.id,source=e.f.sourceId,index=e.i,anchor=e.f.points[e.i]})).ToArray(),triangleOwners=triangleOwners};
        }
        internal static byte[] EncodePavingMetadata(Map source,IReadOnlyList<PavingPatch> patches)
        {
            foreach(var feature in source.features)LaneProfile.RefineFeature(feature);
            var owners=PavingOwners(source);
            var data=PavingMetadata(owners,patches.Where(p=>!p.island).Select(p=>p.Ownership.CacheIndex).ToArray());
            data.edgeKinds=patches.Where(p=>!p.island).SelectMany(p=>Enumerable.Range(0,3).Select(i=>(int)p.EdgeKind(i))).ToArray();
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(data));
        }
        internal static bool RestorePavingCache(Map source,FinishedGeometryStore.Part[] parts,out List<PavingPatch> patches)
        {
            patches=null;
            if(parts==null||parts.Length!=2||parts.Any(p=>p?.vertices==null||p.vertices.Length%3!=0)||parts[0].metadata==null||parts[0].metadata.Length>FinishedGeometryStore.MaximumMetadataBytes||parts[1].metadata?.Length>0)return false;
            foreach(var feature in source.features)LaneProfile.RefineFeature(feature);
            var owners=PavingOwners(source);PavingCacheMetadata data;
            try{data=JsonUtility.FromJson<PavingCacheMetadata>(new UTF8Encoding(false,true).GetString(parts[0].metadata));}
            catch(Exception error)when(error is ArgumentException||error is DecoderFallbackException){return false;}
            if(data==null||data.version!=2||data.edgeKinds==null||data.edgeKinds.Length!=parts[0].vertices.Length||data.edgeKinds.Any(k=>k<0||k>1)||data.nodes==null||data.members==null||data.triangleOwners==null||data.triangleOwners.Length!=parts[0].vertices.Length/3)return false;
            var expected=PavingMetadata(owners,null);
            if(!data.nodes.SequenceEqual(expected.nodes)||data.members.Length!=expected.members.Length)return false;
            for(int i=0;i<data.members.Length;i++)
            {
                var actual=data.members[i];var member=expected.members[i];
                if(actual==null||actual.node!=member.node||actual.feature!=member.feature||actual.source!=member.source||actual.index!=member.index||
                    actual.anchor.x!=member.anchor.x||actual.anchor.y!=member.anchor.y||actual.anchor.z!=member.anchor.z)return false;
            }
            if(data.triangleOwners.Any(i=>i<0||i>=owners.Length))return false;
            var result=new List<PavingPatch>();
            for(int layer=0;layer<2;layer++)for(int i=0;i<parts[layer].vertices.Length;i+=3)
            {
                var outline=new PathD();
                for(int j=0;j<3;j++)
                {
                    var v=parts[layer].vertices[i+j];
                    if(float.IsNaN(v.x)||float.IsInfinity(v.x)||float.IsNaN(v.z)||float.IsInfinity(v.z)||v.y!=0)return false;
                    outline.Add(new PointD(v.x,v.z));
                }
                if(Math.Abs(Clipper.Area(outline))<=.0001)return false;
                result.Add(new PavingPatch{outline=outline,triangles=new PathsD{outline},island=layer==1,Ownership=layer==0?owners[data.triangleOwners[i/3]]:null,edgeKinds=layer==0?new[]{(PavingEdgeKind)data.edgeKinds[i],(PavingEdgeKind)data.edgeKinds[i+1],(PavingEdgeKind)data.edgeKinds[i+2]}:null});
            }
            patches=result;return true;
        }
        void CacheJunctionPaving(Map source,string sourceHash)
        {
            if(finishedStore==null)return;
            string Key(bool flares)=>FinishedGeometryStore.Digest("junction-paving-owned-profile-produced-structures-v9|"+EarthUnscripted.GeometryCacheVersion.Identity+"|flares:"+flares+"|"+sourceHash);
            // These switches limit live generation only. Prefer a complete,
            // compatible offline-produced flare plan even when live flares are off.
            if(!source.smoothJunctionFlaresEnabled)
            {
                var complete=finishedStore.Read(Key(true)).GetAwaiter().GetResult();
                if(RestorePavingCache(source,complete,out var cachedDetail))
                {source.smoothJunctionFlaresEnabled=true;source.preparedPaving=cachedDetail;source.optionalGenerationCapture?.Record("paving.cached-full-flares",sourceHash);return;}
            }
            string key=Key(source.smoothJunctionFlaresEnabled);
            if(DenseDiagnosticsEnabled)DenseStage("finished-cache-read");
            var parts=finishedStore.Read(key).GetAwaiter().GetResult();
            if(DenseDiagnosticsEnabled)DenseStage("finished-cache-restore");
            if(RestorePavingCache(source,parts,out var restored)){source.preparedPaving=restored;source.optionalGenerationCapture?.Record("paving.cache-hit",sourceHash);return;}
            source.optionalGenerationCapture?.Record("paving.cache-miss",sourceHash);
            if(HybridJunctionsEnabled)
            {
                if(TryCompatible33Paving(source,sourceHash))return;
                CacheHybrid32Paving(source,sourceHash);return;
            }
            if(RouteJunctionsEnabled)
            {
                InitializeSurfaceJoins(source);
                source.junctionPreparation=BuildPavingPreparation(source);
                source.regionalJunctions=true;source.junctionRegions=new HashSet<Vector2Int>();source.junctionRegionDetails=new Dictionary<Vector2Int,int>();
                source.preparedPaving=new List<PavingPatch>();
                source.optionalGenerationCapture?.Record("junction33d.area-preparation-ready",sourceHash,count:source.junctionPreparation.owners.Length);
                return;
            }
            if(DenseDiagnosticsEnabled)DenseStage("planner");
            var planned=PlanJunctionPaving(source);
            if(DenseDiagnosticsEnabled)DenseStage("finished-cache-encode");
            ThrowIfJunctionCanceled();
            source.preparedPaving=planned;parts=new FinishedGeometryStore.Part[2];
            for(int layer=0;layer<2;layer++)
            {
                var vertices=source.preparedPaving.Where(p=>p.island==(layer==1)).SelectMany(p=>p.outline).Select(v=>new Vector3((float)v.x,0,(float)v.y)).ToArray();
                parts[layer]=new FinishedGeometryStore.Part{vertices=vertices,normals=Enumerable.Repeat(Vector3.up,vertices.Length).ToArray(),indices=Enumerable.Range(0,vertices.Length).ToArray()};
            }
            parts[0].metadata=EncodePavingMetadata(source,source.preparedPaving);
            ThrowIfJunctionCanceled();
            if(DenseDiagnosticsEnabled)DenseStage("finished-cache-write-enqueue");
            finishedStore.Write(key,parts);
        }
        // Derived inverse membership index. The existing coarse cell lists and
        // producer callers remain authoritative and unchanged. Prepared owners
        // hold private immutable copied SourceIds; preserve original patch order
        // while listing each cell's candidates for each exact ordinal source.
        sealed class PavingSourceCell
        {
            internal readonly List<PavingPatch> Patches;
            internal readonly int Count;
            internal readonly Dictionary<string,List<PavingPatch>> Sources=new Dictionary<string,List<PavingPatch>>(StringComparer.Ordinal);
            internal PavingSourceCell(List<PavingPatch> patches)
            {
                Patches=patches;Count=patches.Count;
                foreach(var patch in patches)
                {
                    if(patch.island||patch.Ownership==null)continue;
                    foreach(var id in patch.Ownership.SourceIds)
                    {
                        if(!Sources.TryGetValue(id,out var selected))Sources.Add(id,selected=new List<PavingPatch>());
                        selected.Add(patch);
                    }
                }
            }
        }
        sealed class PavingSourceIndex
        {
            internal readonly Dictionary<Vector2Int,List<PavingPatch>> Paving;
            internal readonly Dictionary<Vector2Int,PavingSourceCell> Cells=new Dictionary<Vector2Int,PavingSourceCell>();
            internal long Memberships;
            internal PavingSourceIndex(Dictionary<Vector2Int,List<PavingPatch>> paving)
            {
                Paving=paving;
                foreach(var pair in paving)
                {
                    var cell=new PavingSourceCell(pair.Value);Cells.Add(pair.Key,cell);
                    foreach(var selected in cell.Sources.Values)Memberships+=selected.Count;
                }
            }
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map,PavingSourceIndex> pavingSourceIndices=new System.Runtime.CompilerServices.ConditionalWeakTable<Map,PavingSourceIndex>();
        static readonly object pavingSourceIndexGate=new object();
        static void PreparePavingSourceIndex(Map source)
        {
            var paving=source.paving;var index=new PavingSourceIndex(paving);
            lock(pavingSourceIndexGate)
            {
                // Build outside the short publication lock. If another prepare
                // replaced this map's dictionary, this derived index is stale.
                if(!ReferenceEquals(source.paving,paving))return;
                pavingSourceIndices.Remove(source);pavingSourceIndices.Add(source,index);
            }
        }
        List<PavingPatch> PavingForSourceAt(float x,float z,string sourceId)
        {
            var source=AreaAt(x,z)??workingMap;
            if(source?.paving==null)return null;
            var key=new Vector2Int(Mathf.FloorToInt(x/ChunkSize),Mathf.FloorToInt(z/ChunkSize));
            if(!source.paving.TryGetValue(key,out var patches))return null;
            if(!pavingSourceIndices.TryGetValue(source,out var index)||!ReferenceEquals(index.Paving,source.paving)||
                !index.Cells.TryGetValue(key,out var cell)||!ReferenceEquals(cell.Patches,patches)||cell.Count!=patches.Count)
                return patches; // Unprepared/replaced/structurally edited cells use the original query.
            return !string.IsNullOrEmpty(sourceId)&&cell.Sources.TryGetValue(sourceId,out var selected)?selected:null;
        }
        static void PrepareJunctionPaving(Map source)
        {
            source.paving=new Dictionary<Vector2Int,List<PavingPatch>>();
            if(source.preparedPaving==null)source.preparedPaving=PlanInitializedJunctionPaving(source,null);
            foreach(var patch in source.preparedPaving)
            {patch.integerOutline=Clipper.ScalePath64(patch.outline,1000);patch.PrepareQueryBounds();patch.minX=patch.outline.Min(p=>p.x)-.001;patch.maxX=patch.outline.Max(p=>p.x)+.001;patch.minZ=patch.outline.Min(p=>p.y)-.001;patch.maxZ=patch.outline.Max(p=>p.y)+.001;
             int x0=Mathf.FloorToInt((float)patch.minX/ChunkSize),x1=Mathf.FloorToInt((float)patch.maxX/ChunkSize),z0=Mathf.FloorToInt((float)patch.minZ/ChunkSize),z1=Mathf.FloorToInt((float)patch.maxZ/ChunkSize);
             for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){var key=new Vector2Int(x,z);if(!source.paving.TryGetValue(key,out var list))source.paving[key]=list=new List<PavingPatch>();list.Add(patch);}}
            PreparePavingSourceIndex(source);
        }
        List<PavingPatch> PavingAt(float x,float z)
        {var source=AreaAt(x,z)??workingMap;return source?.paving!=null&&source.paving.TryGetValue(new Vector2Int(Mathf.FloorToInt(x/ChunkSize),Mathf.FloorToInt(z/ChunkSize)),out var patches)?patches:null;}
        float PavingVertexHeight(PavingOwnership owner,float x,float z)
        {var context=RuntimeStructuralContext();return SourcePavingVertexHeight(owner,x,z,context.RawHeight,context.Surface,context.Nearby);}
        StructuralSegments StructuralNearby(float x,float z)=>new StructuralSegments(Nearby(x,z));
        static float SourcePavingVertexHeight(PavingOwnership owner,float x,float z,Func<float,float,float> rawHeight,Func<Feature,Vector3,Vector3> surface,Func<float,float,StructuralSegments> queryNearby)
        {
            if(owner==null)
            {
                float distance=float.MaxValue,value=rawHeight(x,z);var nearby=queryNearby(x,z);
                if(nearby.Count>0)foreach(var segment in nearby)
                {var f=segment.feature;if(f.category!="road"||f.bridge||f.tunnel||f.layer!=0)continue;float d=Project(segment,x,z,out float y);if(d>=distance)continue;distance=d;value=surface(f,new Vector3(x,y,z)).y;}
                return value;
            }
            float best=float.MaxValue,height=rawHeight(x,z);Feature selected=null;
            foreach(var entry in owner.entries)
            {
                // Source-local finite segments only: a looping remote piece of
                // the same way cannot become this junction's height authority.
                foreach(int sign in new[]{-1,1})
                {
                    float reach=0;var a=entry.f.points[entry.i];
                    for(int j=entry.i+sign;j>=0&&j<entry.f.points.Length&&reach<35;j+=sign)
                    {
                        var b=entry.f.points[j];float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;
                        var end=length>35-reach?Vector3.Lerp(a,b,(35-reach)/length):b;
                        var segment=new Segment{feature=entry.f,a=a,b=end,centreA=a,centreB=end};
                        float distance=Project(segment,x,z,out float y);
                        if(distance<best){best=distance;height=y;selected=entry.f;}
                        reach+=length;a=b;
                    }
                }
            }
            return selected==null?height:surface(selected,new Vector3(x,height,z)).y;
        }
        float PavingHeight(PavingPatch patch,float x,float z)
        {
            var heights=patch.surfaceHeights;
            if(heights==null)
            {
                heights=patch.outline.Select(v=>PavingVertexHeight(patch.Ownership,(float)v.x,(float)v.y)).ToArray();
                patch.surfaceHeights=heights;
            }
            // Planner and cache both contain triangles. Clip vertices, terrain
            // and gameplay use this very same triangle plane, not a fresh nearest
            // road height that can disagree with the emitted collider interior.
            return PavingTrianglePlane(patch.outline[0],patch.outline[1],patch.outline[2],heights[0],heights[1],heights[2],x,z);
        }
        static float PavingTrianglePlane(PointD a,PointD b,PointD c,float first,float second,float third,float x,float z)
        {
            double denominator=(b.y-c.y)*(a.x-c.x)+(c.x-b.x)*(a.y-c.y);
            if(Math.Abs(denominator)<1e-12)return first;
            double u=((b.y-c.y)*(x-c.x)+(c.x-b.x)*(z-c.y))/denominator;
            double v=((c.y-a.y)*(x-c.x)+(a.x-c.x)*(z-c.y))/denominator;
            return (float)(u*first+v*second+(1-u-v)*third);
        }
        public bool TryJunctionPaving(float x,float z,string sourceId,int layer,bool bridge,bool tunnel,out PavingPatch patch,out float height)
        {
            patch=null;height=0;var patches=PavingForSourceAt(x,z,sourceId);if(patches==null)return false;
            // Triangle runs commonly share one immutable source membership. The
            // query arguments are fixed, so repeat its ownership test only when
            // that exact owner instance changes. This cache expires with this
            // query: it cannot outlive publication or reuse another source/level.
            PavingOwnership supportOwner=null;bool haveOwner=false,supportsOwner=false;
            Point64 queryPoint=default;bool haveQueryPoint=false;
            foreach(var candidate in patches)
            {
                if(candidate.island||candidate.Ownership==null)continue;
                if(haveQueryPoint&&!candidate.MayContainQueryPoint(queryPoint))continue;
                if(!haveOwner||!ReferenceEquals(supportOwner,candidate.Ownership))
                {
                    supportOwner=candidate.Ownership;haveOwner=true;
                    supportsOwner=supportOwner.Supports(sourceId,layer,bridge,tunnel);
                }
                if(!supportsOwner)continue;
                // The original float Contains quantizes this identical point on
                // every triangle. Quantize once, after the same ownership guard.
                if(!haveQueryPoint){queryPoint=new Point64(new PointD(x,z),1000);haveQueryPoint=true;}
                if(!candidate.MayContainQueryPoint(queryPoint)||!candidate.Contains(queryPoint))continue;
                patch=candidate;height=PavingHeight(candidate,x,z);return true;
            }
            return false;
        }
        bool PavingReplacesEdge(Feature feature,Vector3 point,Vector3 outward)
        {
            if(outward.sqrMagnitude<.1f)return false;
            // Existing edge paint is .12 m inside the source paved boundary.
            // Probe 5 mm beyond that boundary (planner precision is 1 mm);
            // only the exact generated patch
            // belonging to this source/level can make this edge internal.
            var probe=point+outward.normalized*.125f;
            return TryJunctionPaving(probe.x,probe.z,feature.sourceId,feature.layer,feature.bridge,feature.tunnel,out var patch,out _)&&
                patch.Ownership.SupportsFeature(feature);
        }
        bool RoadEdgePaintOutsidePaving(Batch batch,Feature feature,Vector3 a,Vector3 b,Vector3 rightA,Vector3 rightB,float halfWidth,float pavingSide,int depth)
        {
            // The old line is .12 m inside its old paved boundary. Clip its
            // whole boundary-probe segment against the actual owned patches,
            // then carry each retained interval back to the unshifted paint.
            // Endpoint/midpoint samples cannot detect a short intervening flare.
            var probeA=a+rightA*(pavingSide*.125f);var probeB=b+rightB*(pavingSide*.125f);
            var cuts=new PathsD();var seen=new HashSet<PavingPatch>();
            for(int z=Mathf.FloorToInt(Mathf.Min(probeA.z,probeB.z)/ChunkSize);z<=Mathf.FloorToInt(Mathf.Max(probeA.z,probeB.z)/ChunkSize);z++)
            for(int x=Mathf.FloorToInt(Mathf.Min(probeA.x,probeB.x)/ChunkSize);x<=Mathf.FloorToInt(Mathf.Max(probeA.x,probeB.x)/ChunkSize);x++)
            {
                var patches=PavingAt((x+.5f)*ChunkSize,(z+.5f)*ChunkSize);if(patches==null)continue;
                foreach(var patch in patches)if(seen.Add(patch)&&!patch.island&&patch.Ownership!=null&&
                    patch.Ownership.Supports(feature.sourceId,feature.layer,feature.bridge,feature.tunnel)&&
                    patch.Ownership.SupportsFeature(feature))cuts.Add(patch.outline);
            }
            if(cuts.Count==0)return false;
            var clipper=new ClipperD(3);clipper.AddOpenSubject(new PathD{new PointD(probeA.x,probeA.z),new PointD(probeB.x,probeB.z)});clipper.AddClip(cuts);
            var closed=new PathsD();var open=new PathsD();
            if(!clipper.Execute(ClipType.Difference,FillRule.NonZero,closed,open))throw new InvalidOperationException("Unclosed junction edge-paint clip");
            var direction=new Vector2(probeB.x-probeA.x,probeB.z-probeA.z);float square=direction.sqrMagnitude;
            if(square<.00000001f)return true;
            foreach(var path in open)
            {
                if(path.Count<2)continue;
                float Station(PointD p)=>Mathf.Clamp01(Vector2.Dot(new Vector2((float)p.x-probeA.x,(float)p.y-probeA.z),direction)/square);
                float first=Station(path[0]),last=Station(path[path.Count-1]);float low=Mathf.Min(first,last),high=Mathf.Max(first,last);
                if(high-low<.000001f)continue;
                RoadPaint(batch,feature,Vector3.Lerp(a,b,low),Vector3.Lerp(a,b,high),Vector3.Lerp(rightA,rightB,low),Vector3.Lerp(rightA,rightB,high),halfWidth,depth,0);
            }
            return true;
        }
        bool RoadVergeOutsidePaving(Batch batch,Feature owner,Vector3 a,Vector3 b,Vector3 rightA,Vector3 rightB,float halfWidth)
        {
            var subject=new PathsD{Positive(new[]{a-rightA*halfWidth,b-rightB*halfWidth,b+rightB*halfWidth,a+rightA*halfWidth})};
            var cuts=new PathsD();
            // Four corners may lie on opposite chunk cells; collect exact
            // triangle intersections from every affected cell, not five probes.
            var bounds=Clipper.GetBounds(subject);var seen=new HashSet<PavingPatch>();
            for(int z=Mathf.FloorToInt((float)bounds.top/ChunkSize);z<=Mathf.FloorToInt((float)bounds.bottom/ChunkSize);z++)
            for(int x=Mathf.FloorToInt((float)bounds.left/ChunkSize);x<=Mathf.FloorToInt((float)bounds.right/ChunkSize);x++)
            {
                var patches=PavingAt((x+.5f)*ChunkSize,(z+.5f)*ChunkSize);if(patches==null)continue;
                foreach(var patch in patches)if(seen.Add(patch)&&!patch.island&&patch.Ownership!=null&&
                    patch.Ownership.Supports(owner.sourceId,owner.layer,owner.bridge,owner.tunnel)&&
                    patch.Ownership.SupportsFeature(owner))cuts.Add(patch.outline);
            }
            if(cuts.Count==0||!Clipper.Intersect(subject,cuts,FillRule.NonZero,3).Any(p=>Math.Abs(Clipper.Area(p))>.000001))return false;
            foreach(var triangle in PavingTriangles(Clipper.Difference(subject,cuts,FillRule.NonZero,3)))
            {
                var vertices=triangle.Select(p=>{
                    var delta=b-a;float t=Mathf.Clamp01(Vector2.Dot(new Vector2((float)p.x-a.x,(float)p.y-a.z),new Vector2(delta.x,delta.z))/Mathf.Max(.0001f,delta.x*delta.x+delta.z*delta.z));
                    return new Vector3((float)p.x,Mathf.Lerp(a.y,b.y,t)-.085f,(float)p.y);
                }).ToArray();
                RoadTopTriangle(batch,vertices[0],vertices[1],vertices[2],false);
            }
            return true;
        }
        bool PavedGround(float x,float z,out float height)
        {height=0;var patches=PavingAt(x,z);if(patches==null)return false;foreach(var p in patches)if(x>=p.minX&&x<=p.maxX&&z>=p.minZ&&z<=p.maxZ&&p.Contains(x,z)){height=PavingHeight(p,x,z)-.20f;return true;}return false;}
        IEnumerable<bool> JunctionPavingRows(Batch asphaltBatch,Batch islandBatch,float x,float z)
        {
            var patches=PavingAt(x+.5f*ChunkSize,z+.5f*ChunkSize);if(patches==null)yield break;
            var clip=new PathsD{new PathD{new PointD(x,z),new PointD(x+ChunkSize,z),new PointD(x+ChunkSize,z+ChunkSize),new PointD(x,z+ChunkSize)}};
            foreach(var patch in patches)
            {
                var contours=Clipper.Intersect(new PathsD{patch.outline},clip,FillRule.NonZero,3);float lift=patch.island?.12f:0;
                foreach(var polygon in contours)
                {
                    var vertices=polygon.Select(p=>new Vector3((float)p.x,PavingHeight(patch,(float)p.x,(float)p.y)+lift,(float)p.y)).ToArray();var batch=patch.island?islandBatch:asphaltBatch;
                    for(int i=1;i<vertices.Length-1;i++)RoadTopTriangle(batch,vertices[0],vertices[i],vertices[i+1]);
                    // Solid walls underneath raised patches. Internal triangle
                    // edges are coplanar; they do not expose a line above the top.
                    for(int i=0;i<vertices.Length;i++){int j=(i+1)%vertices.Length;batch.Quad(vertices[i]+Vector3.down*(.24f+lift),vertices[j]+Vector3.down*(.24f+lift),vertices[j],vertices[i]);}
                }
                yield return true;
            }
        }
    }
}
