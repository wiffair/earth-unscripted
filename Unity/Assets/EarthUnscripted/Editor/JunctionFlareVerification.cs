using System;
using System.Linq;
using System.IO;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Pure planner checks. Root integration owns compiling/running this verifier.
    public static class JunctionFlareVerification
    {
        static void Check(bool value,string message){if(!value)throw new InvalidDataException("Junction flare: "+message);}
        static NewbridgeWorld.Feature Road(string id,Vector3[] points,string[] nodes)
        {
            var stations=new float[points.Length];for(int i=1;i<points.Length;i++)stations[i]=stations[i-1]+Vector3.Distance(points[i-1],points[i]);
            return new NewbridgeWorld.Feature{id=id,sourceId=id,category="road",kind="residential",level="0",width=6,travelWidth=6,laneCount=2,points=points,sourceNodeIds=nodes,sourceStations=stations,laneSections=new[]{new RoadLaneSection{station=0,laneEdges=new[]{-3f,0,3f},pavedLeft=-3,pavedRight=3},new RoadLaneSection{station=stations.Last(),laneEdges=new[]{-3f,0,3f},pavedLeft=-3,pavedRight=3}}};
        }
        static NewbridgeWorld.Map Fixture()=>new NewbridgeWorld.Map{smoothJunctionFlaresEnabled=true,features=new[]{Road("through",new[]{new Vector3(-20,0,0),Vector3.zero,new Vector3(20,0,0)},new[]{"osm:w","osm:join","osm:e"}),Road("approach",new[]{Vector3.zero,new Vector3(0,0,-20)},new[]{"osm:join","osm:s"})}};
        static bool Covers(NewbridgeWorld.Map map,float x,float z)=>NewbridgeWorld.PlanJunctionPaving(map).Any(p=>!p.island&&Clipper.PointInPolygon(new PointD(x,z),p.outline,3)!=PointInPolygonResult.IsOutside);
        public static void Run()
        {
            var map=Fixture();var edges=map.features.SelectMany(f=>f.laneSections).Select(s=>string.Join(",",s.laneEdges)).ToArray();
            Check(Covers(map,4,-4),"constant profile gains approach pavement before through-road edge");
            Check(Covers(map,-4,-4),"both free sides flare");
            Check(edges.SequenceEqual(map.features.SelectMany(f=>f.laneSections).Select(s=>string.Join(",",s.laneEdges))),"running lane edges stay fixed");
            var blocked=Fixture();blocked.buildings=new[]{new NewbridgeWorld.Building{points=new[]{new Vector3(3.8f,0,-4.2f),new Vector3(4.2f,0,-4.2f),new Vector3(4.2f,0,-3.8f),new Vector3(3.8f,0,-3.8f)}}};
            Check(!Covers(blocked,4,-4),"building reduces or omits occupied side");Check(Covers(blocked,-4,-4),"free opposite side remains");
            var disconnected=Fixture();disconnected.features[1].sourceNodeIds[0]="osm:other";Check(!Covers(disconnected,4,-4),"nearby unconnected road grants no flare");
            var raised=Fixture();raised.features[1].bridge=true;Check(!Covers(raised,4,-4),"bridge excluded");
            var tunnel=Fixture();tunnel.features[1].tunnel=true;Check(!Covers(tunnel,4,-4),"tunnel excluded");
            var level=Fixture();level.features[1].level="1";Check(!Covers(level,4,-4),"different level excluded");
            var taper=Fixture();taper.features[1].laneSections[1].pavedRight=5;Check(Covers(taper,4,-4),"linearly varying actual edge receives bounded tangent flare");
            var barrier=Fixture();barrier.mappedBarriers=new[]{new NewbridgeWorld.MappedBarrier{layer=0,width=.2f,height=1,points=new[]{new Vector3(3.8f,0,-4.2f),new Vector3(4.2f,0,-3.8f)}}};
            Check(!Covers(barrier,4,-4),"mapped barrier reduces occupied corner");
            var adjacent=Fixture();adjacent.features=adjacent.features.Concat(new[]{Road("unconnected",new[]{new Vector3(4,0,-10),new Vector3(4,0,-3.1f)},new[]{"osm:a","osm:b"})}).ToArray();Check(!Covers(adjacent,4,-4),"adjacent unrelated road cannot authorize new mouth space");
        }
    }
}
