using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Clipper2Lib;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted.Editor
{
    /// <summary>Frozen pre-memo vehicle projection against the actual consumer.
    /// Seeded native paving planes isolate query semantics; no physical or native
    /// performance assertion is made.</summary>
    public static class VehiclePavingProjectionMemoVerification
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        struct Candidate { public GeoRoad road; public Vector3 a,b; public float start,length; }
        struct Row { public GeoRegion.RoadProjection source; public float surface,gap; public W.PavingPatch patch; }
        static int checks,queries;
        static void Need(bool value,string why){if(!value)throw new InvalidDataException("Vehicle paving memo: "+why);checks++;}
        static bool Bits(float a,float b)=>BitConverter.SingleToInt32Bits(a)==BitConverter.SingleToInt32Bits(b);
        static bool Bits(Vector3 a,Vector3 b)=>Bits(a.x,b.x)&&Bits(a.y,b.y)&&Bits(a.z,b.z);
        static Candidate[] Candidates(GeoRegion region,Vector3 at)
        {
            var cells=(IDictionary)typeof(GeoRegion).GetField("cells",F).GetValue(region);
            var key=new Vector2Int(Mathf.FloorToInt(at.x/80),Mathf.FloorToInt(at.z/80));
            if(!cells.Contains(key))return Array.Empty<Candidate>();
            var result=new List<Candidate>();
            foreach(var item in (IEnumerable)cells[key])
            {
                object Get(string name)=>item.GetType().GetField(name,F).GetValue(item);
                result.Add(new Candidate{road=(GeoRoad)Get("road"),a=(Vector3)Get("a"),b=(Vector3)Get("b"),start=(float)Get("start"),length=(float)Get("length")});
            }
            return result.ToArray();
        }
        // Exact pre-change algorithm: raw height once per road-reference run,
        // actual owned-paving query and node guard for every candidate segment.
        static Row Original(GeoRegion region,W world,Candidate[] candidates,Vector3 at,float support,Func<GeoRoad,float,float,float> height)
        {
            var best=new GeoRegion.RoadProjection(null,at,float.MaxValue,0,0);
            float bestSurface=0,bestGap=float.MaxValue,bestScore=float.MaxValue;bool bestPlausible=false;
            W.PavingPatch bestPatch=null;GeoRoad heightRoad=null;float roadSurface=0;bool haveHeight=false;
            foreach(var c in candidates)
            {
                var delta=c.b-c.a;float square=delta.x*delta.x+delta.z*delta.z;
                float fraction=Mathf.Clamp01(((at.x-c.a.x)*delta.x+(at.z-c.a.z)*delta.z)/Mathf.Max(.001f,square));
                var centre=Vector3.Lerp(c.a,c.b,fraction);float station=c.start+c.length*fraction;
                if(LaneProfile.Has(c.road))centre+=Vector3.Cross(Vector3.up,delta).normalized*LaneProfile.At(c.road,station).PavedCentre;
                float separation=Vector2.Distance(new Vector2(at.x,at.z),new Vector2(centre.x,centre.z));
                float width=region.EffectiveWidth(c.road,station);
                if(!haveHeight||!ReferenceEquals(heightRoad,c.road)){heightRoad=c.road;roadSurface=height(heightRoad,at.x,at.z);haveHeight=true;}
                float surface=roadSurface;W.PavingPatch patch=null;
                if(world&&world.TryJunctionPaving(at.x,at.z,c.road.NativeSourceWay,c.road.layer,c.road.bridge,c.road.tunnel,out var owned,out float y)&&
                    owned.Ownership.SupportsNodes(c.road.NativeSourceWay,c.road.layer,c.road.bridge,c.road.tunnel,c.road.sourceNodeIds,c.road.points))
                {patch=owned;surface=y;}
                if(float.IsNaN(surface)||float.IsInfinity(surface))continue;
                float gap=Mathf.Abs(support-surface);bool plausible=gap<=GeoRegion.VehicleRoadHeightToleranceMetres;
                float score=(patch==null?separation-width*.5f:Mathf.Min(-.001f,separation-width*.5f))+gap*2;
                if(best.Road!=null){if(bestPlausible&&!plausible)continue;if(bestPlausible==plausible&&score>=bestScore)continue;}
                best=new GeoRegion.RoadProjection(c.road,centre,separation,station,width);bestSurface=surface;bestGap=gap;bestScore=score;bestPlausible=plausible;bestPatch=patch;
            }
            return new Row{source=best,surface=bestSurface,gap=bestGap,patch=bestPatch};
        }
        static void Equivalent(GeoRegion region,W world,Vector3 at,float support,Func<GeoRoad,float,float,float> height)
        {
            var expected=Original(region,world,Candidates(region,at),at,support,height);var actual=region.ProjectRoadForVehicle(at,support);
            Need(ReferenceEquals(expected.source.Road,actual.Road),"same exact road occurrence, not just duplicate ID");
            Need(Bits(expected.source.Point,actual.Source.Point)&&Bits(expected.source.Separation,actual.Source.Separation)&&Bits(expected.source.SourceDistance,actual.Source.SourceDistance)&&Bits(expected.source.Width,actual.Source.Width),"bit-exact segment projection, station and width");
            Need(Bits(expected.surface,actual.SurfaceHeight)&&Bits(expected.gap,actual.SurfaceHeightGap),"bit-exact named surface and support gap");
            Need(ReferenceEquals(expected.patch,actual.JunctionPaving),"same exact owned patch and triangle");
            bool plausible=expected.source.Road!=null&&expected.gap<=GeoRegion.VehicleRoadHeightToleranceMetres;
            Need(actual.HasPlausibleHeight==plausible&&actual.OnRoad==(plausible&&(expected.source.EdgeDistance<0||expected.patch!=null)),"same plausible deck and on-road classification");queries++;
        }
        static GeoRoad Road(string id,string source,float x,float y,float width,string node)
        {
            var points=Enumerable.Range(0,257).Select(i=>new Vector3(x,y,-40+i*80f/256)).ToArray();
            var ids=Enumerable.Range(0,points.Length).Select(i=>i==0?node:node+"-"+i).ToArray();
            return new GeoRoad{id=id,NativeSourceWay=source,start=node,end=node+"-end",width=width,points=points,sourceNodeIds=ids};
        }
        static W.PavingOwnership Owner(string source,string node,Vector3 anchor)
        {
            var f=new W.Feature{id=source,sourceId=source,category="road",level="0",points=new[]{anchor,anchor+Vector3.right},sourceNodeIds=new[]{node,node+"-far"}};
            return (W.PavingOwnership)typeof(W.PavingOwnership).GetConstructors(F).Single().Invoke(new object[]{node,new[]{(f,0)},0});
        }
        static W.PavingPatch Patch(W.PavingOwnership owner,float height)
        {
            var p=new W.PavingPatch{outline=new PathD{new PointD(-20,-20),new PointD(20,-20),new PointD(0,20)}};
            typeof(W.PavingPatch).GetProperty("Ownership",F).SetValue(p,owner);
            typeof(W.PavingPatch).GetField("surfaceHeights",F).SetValue(p,new[]{height,height+.25f,height+.5f});return p;
        }
        static void Publish(W world,params W.PavingPatch[] patches)
        {
            var map=new W.Map{minX=-128,minZ=-128,maxX=128,maxZ=128,coreMinX=-128,coreMinZ=-128,coreMaxX=128,coreMaxZ=128,features=Array.Empty<W.Feature>(),preparedPaving=patches.ToList()};
            typeof(W).GetMethod("PrepareJunctionPaving",F).Invoke(null,new object[]{map});typeof(W).GetField("workingMap",F).SetValue(world,map);
        }
        public static void Run()
        {
            checks=queries=0;var root=new GameObject("Vehicle projection paving run memo fixture");var world=root.AddComponent<W>();world.enabled=false;
            try
            {
                var lower=Road("duplicate","source-A",0,0,8,"osm:node-A");
                var upper=Road("duplicate","source-A",0,8,32,"osm:node-A");
                var side=Road("side","source-B",12,0,7,"osm:node-B");
                var wrong=Road("wrong-node","source-A",0,0,48,"osm:foreign");
                var bridge=Road("bridge","source-A",0,16,32,"osm:node-A");bridge.bridge=true;bridge.layer=1;
                var tunnel=Road("tunnel","source-A",0,-8,32,"osm:node-A");tunnel.tunnel=true;
                lower.NativeLaneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-3,pavedRight=5,laneEdges=new[]{-2f,1,4}},new RoadLaneSection{station=80,pavedLeft=-4,pavedRight=6,laneEdges=new[]{-3f,1,5}}};
                lower.NativeLaneStations=Enumerable.Range(0,257).Select(i=>i*80f/256).ToArray();
                var roads=new[]{lower,upper,side,lower,wrong,bridge,tunnel,side};
                var region=new GeoRegion{roads=roads,waters=Array.Empty<GeoWater>()};typeof(GeoRegion).GetField("NativeWorld",F).SetValue(region,world);region.RebuildRenderQueryIndexesOnly(true);
                var height=(Func<GeoRoad,float,float,float>)typeof(GeoRegion).GetMethod("RoadSurfaceHeightForRoad",F).CreateDelegate(typeof(Func<GeoRoad,float,float,float>),region);
                var first=Patch(Owner("source-A","osm:node-A",lower.points[0]),2);var second=Patch(Owner("source-B","osm:node-B",side.points[0]),4);Publish(world,first,second);
                var candidates=Candidates(region,Vector3.zero);int runs=0;GeoRoad prior=null;foreach(var c in candidates){if(!ReferenceEquals(prior,c.road))runs++;prior=c.road;}
                Need(candidates.Length>1000&&runs>=8,"many same-road segments and nonconsecutive repeated road references exercised");
                foreach(float x in new[]{-25f,-4f,0f,2f,6f,12f,24f})foreach(float z in new[]{-39f,-20f,-.001f,0f,8f,19.99f,39f})foreach(float support in new[]{-8f,0f,2f,2.9f,4f,8f,16f})Equivalent(region,world,new Vector3(x,0,z),support,height);
                Need(region.ProjectRoadForVehicle(Vector3.zero,2.375f).JunctionPaving==first,"actual owner/node patch reaches gameplay classification");
                Need(ReferenceEquals(region.ProjectRoadForVehicle(Vector3.zero,8).Road,upper),"same source/node label on an upper deck cannot borrow lower patch");
                // Replacing the whole map must take effect on the next query.
                var replacement=Patch(Owner("source-A","osm:node-A",lower.points[0]),6);Publish(world,replacement,second);
                Equivalent(region,world,Vector3.zero,6.375f,height);Need(region.ProjectRoadForVehicle(Vector3.zero,6.375f).JunctionPaving==replacement,"new map publication cannot reuse old patch/height");
                // Source and node changes between queries must be revalidated.
                lower.sourceNodeIds[0]="osm:foreign";Equivalent(region,world,Vector3.zero,6.375f,height);
                lower.sourceNodeIds[0]="osm:node-A";lower.NativeSourceWay="unknown";Equivalent(region,world,Vector3.zero,6.375f,height);
                lower.NativeSourceWay="source-A";Equivalent(region,world,Vector3.zero,6.375f,height);
                Publish(world);Equivalent(region,world,Vector3.zero,0,height);Need(region.ProjectRoadForVehicle(Vector3.zero,0).JunctionPaving==null,"no new-map paving cannot retain an earlier owned result");
                Need(region.ProjectRoadForVehicle(new Vector3(float.NaN,0,0),0).Road==null&&region.ProjectRoadForVehicle(Vector3.zero,float.PositiveInfinity).Road==null,"invalid coordinates/support remain refused");
                UnityEngine.Debug.Log("VEHICLE PAVING PROJECTION MEMO PASS checks="+checks+" queries="+queries+" candidates="+candidates.Length+" runs="+runs+"; no native performance claim");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
