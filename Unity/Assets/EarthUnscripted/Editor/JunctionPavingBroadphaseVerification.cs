using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Pure finite fixtures. Also run against the frozen pre-index planner and
    // compare complete ordered triangle/membership/edge hashes in extraction.
    public static class JunctionPavingBroadphaseVerification
    {
        static void Check(bool okay,string why){if(!okay)throw new InvalidOperationException("Paving broad phase: "+why);}
        static NewbridgeWorld.Feature Road(string id,params Vector3[] points)
        {
            var stations=new float[points.Length];for(int i=1;i<points.Length;i++)stations[i]=stations[i-1]+Vector3.Distance(points[i-1],points[i]);
            return new NewbridgeWorld.Feature{id=id,sourceId=id,category="road",kind="residential",level="0",width=6,travelWidth=6,laneCount=2,points=points,sourceNodeIds=points.Select((p,i)=>p.x==0&&p.z==0?"osm:join":"osm:"+id+i).ToArray(),sourceStations=stations,laneSections=new[]{new RoadLaneSection{station=0,laneEdges=new[]{-3f,0,3f},pavedLeft=-3,pavedRight=3},new RoadLaneSection{station=stations.Last(),laneEdges=new[]{-3f,0,3f},pavedLeft=-3,pavedRight=3}}};
        }
        static NewbridgeWorld.Map T()=>new NewbridgeWorld.Map{features=new[]{Road("through",new Vector3(-20,0,0),Vector3.zero,new Vector3(20,0,0)),Road("approach",Vector3.zero,new Vector3(0,0,-20))}};
        static Vector3[] Box(float left,float top,float right,float bottom)=>new[]{new Vector3(left,0,top),new Vector3(right,0,top),new Vector3(right,0,bottom),new Vector3(left,0,bottom)};
        static PathD Rect(double left,double top,double right,double bottom)=>new PathD{new PointD(left,top),new PointD(right,top),new PointD(right,bottom),new PointD(left,bottom)};
        static bool Covers(List<NewbridgeWorld.PavingPatch> patches,float x,float z)=>patches.Any(p=>!p.island&&p.Contains(x,z));
        static void Clear(List<NewbridgeWorld.PavingPatch> patches,PathsD obstacle,string why)
        {Check(patches.All(p=>p.island||!Clipper.Intersect(new PathsD{p.outline},obstacle,FillRule.NonZero,3).Any(r=>Math.Abs(Clipper.Area(r))>.000001)),why);}
        public static void Run()
        {
            var noJunction=new NewbridgeWorld.Map{features=Array.Empty<NewbridgeWorld.Feature>(),buildings=new[]{new NewbridgeWorld.Building{points=new[]{new Vector3(float.NaN,0,0),new Vector3(1,0,0),new Vector3(1,0,1)}}},mappedBarriers=new[]{new NewbridgeWorld.MappedBarrier{width=.2f,height=1,points=new[]{new Vector3(float.NaN,0,0),Vector3.zero}}}};
            Check(NewbridgeWorld.PlanJunctionPaving(noJunction).Count==0,"unknown bounds on no-junction empty subjects remain a no-op without eager offsetting");
            noJunction.buildings=new[]{new NewbridgeWorld.Building{points=null},null};noJunction.mappedBarriers=new NewbridgeWorld.MappedBarrier[]{null};
            Check(NewbridgeWorld.PlanJunctionPaving(noJunction).Count==0,"missing unknown footprints stay deferred on empty subjects");
            var empty=NewbridgeWorld.PlanJunctionPaving(T());Check(Covers(empty,4,-4),"free mouth control");
            var giant=T();giant.buildings=new[]{new NewbridgeWorld.Building{points=Box(3.8f,-1000,2000,-3.8f)}};
            var gp=NewbridgeWorld.PlanJunctionPaving(giant);Check(!Covers(gp,4,-4)&&Covers(gp,-4,-4),"remote-centred giant footprint blocks the actual mouth");
            foreach(float offset in new[]{.349f,.35f,.351f,.369f,.37f,.371f})
            {
                var boundary=T();boundary.buildings=new[]{new NewbridgeWorld.Building{points=Box(4+offset,-4.2f,5,-3.8f)}};
                var bp=NewbridgeWorld.PlanJunctionPaving(boundary);
                var footprint=new PathsD{new PathD(boundary.buildings[0].points.Select(p=>new PointD(p.x,p.z)))};
                Clear(bp,Clipper.InflatePaths(footprint,.35,JoinType.Round,EndType.Polygon),"exact offset boundary preserves full building separation");
            }
            var wide=T();var unrelated=Road("wide",new Vector3(15,0,-20),new Vector3(15,0,10));
            unrelated.width=1;foreach(var row in unrelated.laneSections){row.pavedLeft=-12;row.pavedRight=1;}
            wide.features=wide.features.Concat(new[]{unrelated}).ToArray();
            var wp=NewbridgeWorld.PlanJunctionPaving(wide);Check(!Covers(wp,4,-4),"actual asymmetric profile wider than scalar width constrains mouth");
            var longBarrier=T();longBarrier.mappedBarriers=new[]{new NewbridgeWorld.MappedBarrier{layer=0,width=.2f,height=1,points=new[]{new Vector3(4,0,-1000),new Vector3(4,0,1000)}}};
            Check(!Covers(NewbridgeWorld.PlanJunctionPaving(longBarrier),4,-4),"long barrier with distant endpoints crosses mouth");
            var near=T();near.features=near.features.Concat(new[]{Road("near",new Vector3(4,0,-10),new Vector3(4,0,-3.1f))}).ToArray();Check(!Covers(NewbridgeWorld.PlanJunctionPaving(near),4,-4),"near unrelated ribbon blocks mouth");
            var far=T();far.buildings=Enumerable.Range(0,96).Select(i=>new NewbridgeWorld.Building{points=Box(1000+i*20,1000,1004+i*20,1004)}).ToArray();
            far.mappedBarriers=Enumerable.Range(0,96).Select(i=>new NewbridgeWorld.MappedBarrier{layer=0,width=.2f,height=1,points=new[]{new Vector3(1000+i*20,0,1100),new Vector3(1005+i*20,0,1100)}}).ToArray();
            far.features=far.features.Concat(Enumerable.Range(0,96).Select(i=>Road("far"+i,new Vector3(1000+i*20,0,1200),new Vector3(1000+i*20,0,1210)))).ToArray();
            Check(Covers(NewbridgeWorld.PlanJunctionPaving(far),4,-4),"many distant blockers preserve free mouth");
            for(int variation=0;variation<8;variation++)
            {
                var mixed=T();mixed.features=mixed.features.Concat(far.features.Skip(2)).ToArray();
                mixed.buildings=far.buildings.Concat(new[]{new NewbridgeWorld.Building{points=Box(3.5f+variation*.13f,-4.8f,5.8f,-3.2f)}}).ToArray();
                mixed.mappedBarriers=far.mappedBarriers.Concat(new[]{new NewbridgeWorld.MappedBarrier{layer=variation%2,width=.2f,height=1,points=new[]{new Vector3(-4,0,-1000),new Vector3(-4,0,1000)}}}).ToArray();
                if(variation%2==1){Array.Reverse(mixed.buildings);Array.Reverse(mixed.mappedBarriers);}
                var mp=NewbridgeWorld.PlanJunctionPaving(mixed);Clear(mp,new PathsD{new PathD(mixed.buildings.Single(h=>h.points[0].x<100).points.Select(p=>new PointD(p.x,p.z)))},"mixed nearby/distant blockers preserve exact building exclusion");
            }
            // A closed split one-way square creates a protected hole/refuge.
            var ring=T();var loop=new[]{new Vector3(30,0,30),new Vector3(44,0,30),new Vector3(44,0,44),new Vector3(30,0,44),new Vector3(30,0,30)};
            ring.features=ring.features.Concat(Enumerable.Range(0,4).Select(i=>{var f=Road("ring"+i,loop[i],loop[i+1]);f.oneway=true;return f;})).ToArray();
            var rp=NewbridgeWorld.PlanJunctionPaving(ring);Check(!Covers(rp,37,37),"protected hole receives no asphalt");Check(rp.Any(p=>p.island&&p.Contains(37,37)),"small split one-way hole retains raised island");
            ring.buildings=new[]{new NewbridgeWorld.Building{points=Box(36,36,38,38)}};
            var hp=NewbridgeWorld.PlanJunctionPaving(ring);Check(!hp.Any(p=>p.island&&p.Contains(37,37)),"building footprint clips island independently of offset asphalt");
            IndexChecks();Debug.Log("PAVING BROAD PHASE FINITE FIXTURES PASS");
        }
        static void IndexChecks()
        {
            const BindingFlags all=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
            var definition=typeof(NewbridgeWorld).GetNestedType("PavingBoundsIndex`1",BindingFlags.NonPublic);if(definition==null)return; // Frozen baseline has no index.
            var type=definition.MakeGenericType(typeof(PathD));
            var unknown=new PathD{new PointD(double.NaN,0)};var giant=Rect(-2000,-.1,2000,.1);var near=Rect(0,0,.5,.5);var exact=Rect(1.37,0,2,.5);
            var paths=new[]{Rect(100,100,101,101),near,unknown,giant,exact}.Concat(Enumerable.Range(0,30).Select(i=>Rect(200+i*10,200,201+i*10,201))).ToArray();
            var index=Activator.CreateInstance(type,all,null,new object[]{paths,(Func<PathD,PathsD>)(p=>new PathsD{p})},null);
            var query=type.GetMethod("Query",all);var subject=new PathsD{Rect(0,0,1,1)};
            var found=((IEnumerable<PathD>)query.Invoke(index,new object[]{subject,.37})).ToArray();
            Check(found.SequenceEqual(new[]{near,unknown,giant,exact}),"full footprint, unknown and exact expansion boundary retained in original order; provably far excluded");
            var narrow=((IEnumerable<PathD>)query.Invoke(index,new object[]{subject,.369})).ToArray();Check(!narrow.Contains(exact),"provably beyond exact expansion excluded");
            var uncertain=((IEnumerable<PathD>)query.Invoke(index,new object[]{new PathsD{unknown},0d})).ToArray();Check(uncertain.SequenceEqual(paths),"unknown subject retains every original candidate");
            Check(!((IEnumerable<PathD>)query.Invoke(index,new object[]{new PathsD(),.37})).Any(),"empty subject has no clipping work");
        }
    }
}
