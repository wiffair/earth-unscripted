using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    public static class SignalRoadsideFallbackVerification
    {
        static int checks;
        static void Check(bool value,string label){if(!value)throw new Exception("SIGNAL ROADSIDE FALLBACK FAIL "+label);checks++;}
        static Native.Control Head(string id,float z,bool secondary=true)=>new Native.Control{id=id,kind="traffic_signals",group="junction",signalApproach="approach",direction=1,dz=1,z=z,station=z+30,signalSecondary=secondary};
        static Native.Feature Own(bool reverse=false)
        {
            var road=new Native.Feature{id="own",category="road",width=4,points=new[]{new Vector3(0,0,-30),Vector3.zero},sourceNodeIds=new[]{"osm:start","osm:end"},controls=new[]{Head("primary",-20,false),Head("secondary",0)}};
            if(reverse){Array.Reverse(road.points);Array.Reverse(road.sourceNodeIds);foreach(var c in road.controls)c.direction=-1;}
            return road;
        }
        static Native.Feature Cross(float y=0,float width=4)=>new Native.Feature{id="cross",category="road",width=width,points=new[]{new Vector3(-40,y,0),new Vector3(40,y,0)}};
        static TrafficControlLayout Layout(Native.Feature own,int side=1,params Native.Feature[] others)=>new TrafficControlLayout(new Native.Map{features=new[]{own}.Concat(others).ToArray()},side);
        static TrafficControlLayout.Placement Secondary(TrafficControlLayout layout)=>layout.Items.SingleOrDefault(p=>p.control.id=="secondary");
        static void Relocated(Native.Feature road,int side,string label)
        {
            string before=JsonUtility.ToJson(road);var layout=Layout(road,side,Cross());var p=Secondary(layout);
            Check(p!=null&&Mathf.Abs(p.position.z+3)<.001f,label+" first clear station is 3m upstream");
            Check(layout.ClearOfRoads(p.position)&&Mathf.Sign(p.position.x)==side,label+" same traffic side and full clearance");
            Check(ReferenceEquals(p.control,road.controls[1])&&JsonUtility.ToJson(road)==before,label+" original control/phase/stop ownership unchanged");
        }
        public static void Run()
        {
            checks=0;
            foreach(int side in new[]{1,-1})
            {
                var own=Own();var p=Secondary(Layout(own,side));Check(p.position==new Vector3(3*side,0,0),"ordinary original candidate unchanged");
                Relocated(Own(),side,"ordinary fallback "+side);Relocated(Own(true),side,"reversed source "+side);
            }
            var asymmetric=Own();asymmetric.roadCentreOffset=1;Relocated(asymmetric,1,"asymmetric source centre");
            var profiled=Own();profiled.laneSections=new[]{new RoadLaneSection{station=0,laneEdges=new[]{-2f,2f},pavedLeft=-2,pavedRight=4},new RoadLaneSection{station=30,laneEdges=new[]{-2f,2f},pavedLeft=-2,pavedRight=4}};
            Relocated(profiled,1,"profile width and centre at moved station");
            foreach(int mounting in new[]{-1,1}){var own=Own();own.controls[1].mountSide=mounting;Check(Secondary(Layout(own,1,Cross()))==null,"explicit mounting never relocated "+mounting);}
            var slope=Own();slope.points[0].y=-1.5f;slope.controls[0].y=-1;var slopePlacement=Secondary(Layout(slope,1,Cross()));Check(slopePlacement!=null&&Mathf.Abs(slopePlacement.position.y+.15f)<.001f,"moved anchor uses own-road interpolated physical height");
            var mapped=Own();mapped.controls[1].signalStopMapped=true;Check(Secondary(Layout(mapped,1,Cross()))==null,"explicit mapped secondary stop remains fixed");
            var stacked=Own();Check(Secondary(Layout(stacked,1,Cross(10))).position==new Vector3(3,0,0),"stacked road does not force relocation or height swap");
            var blocked=Own();Check(Secondary(Layout(blocked,1,Cross(0,30)))==null,"all bounded candidates blocked: omit head");
            var degenerate=Own();degenerate.points=new[]{Vector3.zero,Vector3.zero};Check(Secondary(Layout(degenerate,1,Cross()))==null,"degenerate own topology fails closed");
            var node=Own();node.points=new[]{new Vector3(0,0,-30),new Vector3(0,0,-2),Vector3.zero};node.sourceNodeIds=new[]{"osm:start","osm:unrelated","osm:end"};Check(Secondary(Layout(node,1,Cross()))==null,"cannot cross unrelated source node");
            var stop=Own();stop.controls[0].z=-2;Check(Secondary(Layout(stop,1,Cross()))==null,"cannot move upstream of controlling primary stop plane");
            var unknown=Own();unknown.sourceNodeIds=null;Check(Secondary(Layout(unknown,1,Cross()))==null,"missing topology provenance fails closed");
            var primary=Own();primary.controls[1].signalSecondary=false;var primaryBefore=JsonUtility.ToJson(primary.controls[1]);var primaryLayout=Layout(primary,1,Cross());var primaryLine=Secondary(primaryLayout);
            Check(primaryLine!=null&&!primaryLine.renderHead&&TrafficControlPhase.HasStopLine(primaryLine.control)&&primaryLine.position==primaryLine.control.Position,"unplaceable primary retains line-only placement without fabricated pole");
            Check(ReferenceEquals(primaryLine.control,primary.controls[1])&&JsonUtility.ToJson(primary.controls[1])==primaryBefore,"unplaceable primary stop/control identity unchanged");
#if UNITY_EDITOR
            var renderRoot=new GameObject("Unplaceable signal line verification");
            try
            {
                TrafficControlVisual.Create(renderRoot.transform,primaryLine.control,primary.width,"US",1,roadsidePosition:primaryLine.position,createHead:primaryLine.renderHead,createLine:true);
                var children=renderRoot.GetComponentsInChildren<Transform>(true);
                Check(children.Any(t=>t.name=="Mapped stop/give-way line")&&children.Any(t=>t.name=="Stop line"),"actual production renderer creates primary stop line");
                Check(!children.Any(t=>t.name=="Post"||t.name=="Sign structure"||t.name=="Signal housing"||t.name=="Signal lens"),"actual production renderer creates no roadside head/post for failed placement");
            }
            finally{UnityEngine.Object.DestroyImmediate(renderRoot);}
#endif
            var adjacent=Own();adjacent.controls=new[]{Head("blocked-stop",0,false),Head("clear-stop",-2.8f,false)};foreach(var c in adjacent.controls)c.kind="stop";
            var adjacentLayout=Layout(adjacent,1,Cross());Check(adjacentLayout.Items.Single(p=>p.control.id=="blocked-stop").renderHead==false&&adjacentLayout.Items.Single(p=>p.control.id=="clear-stop").renderHead,"new line-only records never suppress a previously accepted nearby head");
            var line=Own();line.controls[1].signalStopOnly=true;Check(Secondary(Layout(line,1,Cross())).position==Vector3.zero,"line-only control retained at source anchor");
            Debug.Log("SIGNAL ROADSIDE FALLBACK PASS "+checks+" numeric checks; renderer/native evidence remains separate");
        }
        public static void RunRetainedMap(string path)
        {
            var map=JsonUtility.FromJson<Native.Map>(File.ReadAllText(path));string before=JsonUtility.ToJson(map);var layout=new TrafficControlLayout(map,1);
            var p=layout.Items.SingleOrDefault(item=>item.control.id=="496990369:9121386338:1:traffic_signals");
            Check(p!=null&&layout.ClearOfRoads(p.position),"retained map selected secondary has fully clear placement");
            Check((p.position-new Vector3(194.62299f,17.882522f,-63.86899f)).sqrMagnitude<.0001f,"retained map first clear candidate matches independent replay");
            Check(JsonUtility.ToJson(map)==before,"retained source map unchanged");Debug.Log("SIGNAL RETAINED MAP PASS position="+p.position+"; layout proof only, native scene verification pending");
        }
        public static void Batch(){try{Run();string path=Environment.GetEnvironmentVariable("EARTH_SIGNAL_RETAINED_MAP");if(!string.IsNullOrEmpty(path))RunRetainedMap(path);EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
