using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthUnscripted.NewbridgePrototype;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class TunnelLightingVerification
    {
        static int checks;
        static void Check(bool value,string text){if(!value)throw new Exception("TUNNEL LIGHTING FAIL: "+text);checks++;Debug.Log("TUNNEL LIGHTING PASS: "+text);}
        static NewbridgeWorld.Feature Road()=>new NewbridgeWorld.Feature{id="tunnel-a",sourceId="42",category="road",tunnel=true,width=8,tunnelClearance=5,points=new[]{new Vector3(0,-20,0),new Vector3(0,-19,200)}};
        static NewbridgeWorld.Map Map(NewbridgeWorld.Feature road,float min=-100,float max=1000)=>new NewbridgeWorld.Map{coreMinX=-100,coreMaxX=100,coreMinZ=min,coreMaxZ=max,features=new[]{road}};
        static List<TunnelLightingLayout.Fixture> All(TunnelLightingLayout layout){var result=new List<TunnelLightingLayout.Fixture>();layout.Nearby(new Vector3(0,-17,100),500,result,512);return result;}
        static bool Same(TunnelLightingLayout layout,Vector3 a,Vector3 b)=>
            layout.TryLitBoreIdentity(a,out string sourceA,out int layerA)&&layout.TryLitBoreIdentity(b,out string sourceB,out int layerB)&&sourceA==sourceB&&layerA==layerB;
        public static void Batch()
        {try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
        public static void Run()
        {
            try
            {
                var road=Road();var layout=new TunnelLightingLayout(new[]{Map(road)});var fixtures=All(layout);
                Check(fixtures.Count>=16&&fixtures.Count<=20,"a long untagged road bore gets regular lamps on both sides");
                Check(fixtures.All(f=>Mathf.Abs(f.position.y-f.floor-4.8f)<.001f&&f.roof-f.position.y>.19f&&Mathf.Abs(f.position.x)<4),"fittings follow fitted road height and remain below the ceiling above the vehicle envelope");
                Check(new TunnelLightingLayout(new[]{Map(road),Map(road)}).Count==layout.Count,"overlapping resident source maps never duplicate fixtures");
                var split=new TunnelLightingLayout(new[]{Map(road,-100,100),Map(road,100,1000)});Check(split.Count==layout.Count,"adjacent core ownership preserves complete-way spacing and fitting count");
                Check(All(split).Select(f=>f.position).OrderBy(p=>p.z).SequenceEqual(fixtures.Select(f=>f.position).OrderBy(p=>p.z)),"split cores retain identical fitted lamp positions");
                var first=Road();first.points=new[]{new Vector3(0,-20,0),new Vector3(0,-19.4f,120)};first.tunnelSourceLength=200;
                var second=Road();second.points=new[]{new Vector3(0,-19.6f,80),new Vector3(0,-19,200)};second.tunnelStartStation=80;second.tunnelSourceLength=200;
                var halos=All(new TunnelLightingLayout(new[]{Map(first,-100,100),Map(second,100,1000)}));
                Check(halos.Count==fixtures.Count&&halos.All(a=>fixtures.Any(b=>(a.position-b.position).sqrMagnitude<.00001f)),"differently clipped sloping halos retain the complete source-way lamp phase");
                road.signLighting="no";Check(new TunnelLightingLayout(new[]{Map(road)}).Count==0,"explicit unlit roads remain unlit");
                road=Road();road.points=new[]{Vector3.zero,new Vector3(0,0,30)};Check(new TunnelLightingLayout(new[]{Map(road)}).Count==0,"an untagged short underpass does not invent a long-tunnel lighting scheme");
                road.signLighting="yes";Check(new TunnelLightingLayout(new[]{Map(road)}).Count>0,"explicitly lit short tunnels use their source lighting tag");
                var shortA=Road();shortA.sourceId="short-a";shortA.points=new[]{Vector3.zero,new Vector3(0,0,60)};shortA.sourceNodeIds=new[]{"osm:1","osm:2"};
                var shortB=Road();shortB.sourceId="short-b";shortB.points=new[]{new Vector3(0,0,60),new Vector3(0,0,120)};shortB.sourceNodeIds=new[]{"osm:2","osm:3"};
                Check(new TunnelLightingLayout(new[]{Map(shortA),Map(shortB)}).Count>=8,"a long bore split across connected short OSM ways still receives automatic lights");
                var connectedIdentity=new TunnelLightingLayout(new[]{Map(shortA),Map(shortB)});
                Check(Same(connectedIdentity,new Vector3(0,1,57),new Vector3(0,3,64))&&connectedIdentity.IsInsideLitBore(new Vector3(0,1,60)),"actual car and camera can straddle a proven connected OSM bore-way boundary");
                var parallel=Road();parallel.sourceId="parallel";parallel.points=new[]{new Vector3(9,-20,0),new Vector3(9,-19,200)};
                Check(!Same(new TunnelLightingLayout(new[]{Map(Road()),Map(parallel)}),new Vector3(0,-18,100),new Vector3(9,-17,100)),"two eligible parallel bores cannot share camera ambient correction");
                shortB.signLighting="no";
                Check(!Same(new TunnelLightingLayout(new[]{Map(shortA),Map(shortB)}),new Vector3(0,1,57),new Vector3(0,3,64)),"a shared OSM node never authorizes a lit=no adjoining bore");
                shortB.signLighting=null;
                shortB.layer=-1;Check(new TunnelLightingLayout(new[]{Map(shortA),Map(shortB)}).Count==0,"different tunnel levels cannot combine their lengths");
                road=Road();road.tunnelLamps=new[]{new NewbridgeWorld.TunnelLamp{station=20,offset=-2},new NewbridgeWorld.TunnelLamp{station=float.NaN,offset=0}};
                fixtures=All(new TunnelLightingLayout(new[]{Map(road)}));Check(fixtures.Count(f=>f.mapped)==1&&fixtures.Count>10,"mapped lamp positions override their neighbourhood while unmapped distant sections retain fallback lights");
                var far=new List<TunnelLightingLayout.Fixture>();layout.Nearby(new Vector3(0,1000,0),20,far,20);Check(far.Count==0,"vertical distance excludes unrelated surface and stacked-road views");
                layout.Nearby(new Vector3(0,-17,100),500,far,3);Check(far.Count==3,"nearby visual selection obeys a fixed budget");
                Check(layout.IsInsideLitBore(new Vector3(0,-18.8f,100)),"lit bore containment follows its fitted sloping road");
                Check(!layout.IsInsideLitBore(new Vector3(5,-18.8f,100))&&!layout.IsInsideLitBore(new Vector3(0,-18.8f,-1)),"outside pavement and beyond portal cannot borrow nearby fixtures");
                Check(!layout.IsInsideLitBore(new Vector3(0,0,100))&&!layout.IsInsideLitBore(new Vector3(0,-25,100)),"surface level and below-floor positions cannot select an underground bore");
                var dark=Road();dark.sourceId="dark";dark.signLighting="no";
                var adjacent=Road();adjacent.sourceId="adjacent";adjacent.points=new[]{new Vector3(9,-20,0),new Vector3(9,-19,200)};
                var beside=new TunnelLightingLayout(new[]{Map(dark),Map(adjacent)});
                Check(!beside.IsInsideLitBore(new Vector3(0,-18.8f,100))&&beside.IsInsideLitBore(new Vector3(9,-18.8f,100)),"explicit lit=no resolves its own bore even beside an eligible lit bore");
                var excluded=Road();excluded.sourceId="short-excluded";excluded.points=new[]{new Vector3(0,-20,0),new Vector3(0,-20,30)};
                Check(!new TunnelLightingLayout(new[]{Map(excluded),Map(adjacent)}).IsInsideLitBore(new Vector3(0,-19.3f,15)),"short excluded passages cannot borrow adjacent lighting");
                adjacent.points=dark.points;adjacent.layer=-1;
                Check(!new TunnelLightingLayout(new[]{Map(dark),Map(adjacent)}).IsInsideLitBore(new Vector3(0,-18.8f,100)),"unknown overlapping bore ownership fails closed across layers and tags");
                adjacent.points=new[]{new Vector3(0,-10,0),new Vector3(0,-9,200)};
                var stacked=new TunnelLightingLayout(new[]{Map(dark),Map(adjacent)});
                Check(!stacked.IsInsideLitBore(new Vector3(0,-18.8f,100))&&stacked.IsInsideLitBore(new Vector3(0,-8.8f,100)),"stacked levels resolve the actual fitted-height bore before lighting eligibility");
                var unknown=Road();unknown.sourceId="";unknown.id=null;
                Check(!new TunnelLightingLayout(new[]{Map(unknown)}).IsInsideLitBore(new Vector3(0,-18.8f,100)),"unknown source identity fails closed");
                var boundaryLit=Road();boundaryLit.sourceId="boundary-lit";boundaryLit.signLighting="yes";boundaryLit.points=new[]{new Vector3(0,-20,0),new Vector3(0,-20,100)};
                var boundaryDark=Road();boundaryDark.sourceId="boundary-dark";boundaryDark.signLighting="no";boundaryDark.points=new[]{new Vector3(0,-20,100),new Vector3(0,-20,200)};
                var boundaryLayout=new TunnelLightingLayout(new[]{Map(boundaryLit),Map(boundaryDark)});
                Check(boundaryLayout.IsInsideLitBore(new Vector3(0,-19.3f,99))&&!boundaryLayout.IsInsideLitBore(new Vector3(0,-19.3f,100))&&!boundaryLayout.IsInsideLitBore(new Vector3(0,-19.3f,101)),"lighting never leaks across a source-way lit=yes to lit=no boundary");
                var passage=Road();passage.tunnelKind="building_passage";
                Check(!new TunnelLightingLayout(new[]{Map(passage)}).IsInsideLitBore(new Vector3(0,-18.8f,100)),"excluded long building passage remains a dark occupancy candidate");
                var cut=new TunnelLightingLayout(new[]{Map(Road(),100,150)});
                Check(!cut.IsInsideLitBore(new Vector3(0,-18.8f,99))&&cut.IsInsideLitBore(new Vector3(0,-18.8f,100))&&!cut.IsInsideLitBore(new Vector3(0,-18.8f,150)),"bore containment respects half-open published core ownership");
                Check(split.IsInsideLitBore(new Vector3(0,-18.8f,100)),"duplicate source ownership at a core boundary retains lit-bore containment");
                var offset=Road();offset.width=4;offset.roadCentreOffset=4;
                var offsetLayout=new TunnelLightingLayout(new[]{Map(offset)});
                Check(!offsetLayout.IsInsideLitBore(new Vector3(0,-18.8f,100))&&offsetLayout.IsInsideLitBore(new Vector3(4,-18.8f,100)),"scalar pavement centre offset defines actual containment footprint");
                offset.laneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-7,pavedRight=-3,laneEdges=new[]{-7f,-3f}},new RoadLaneSection{station=200,pavedLeft=-5,pavedRight=-1,laneEdges=new[]{-5f,-1f}}};
                var profiled=new TunnelLightingLayout(new[]{Map(offset)});
                Check(profiled.IsInsideLitBore(new Vector3(-4,-18.8f,100))&&!profiled.IsInsideLitBore(new Vector3(4,-18.8f,100)),"source lane profile footprint takes precedence over scalar width and offset");
                var lightObject=new GameObject("Isolated tunnel-light proof");var light=lightObject.AddComponent<Light>();TunnelLightingController.ConfigureLight(light);
                Check(light.type==LightType.Spot&&light.shadows==LightShadows.None&&light.range<=20&&light.intensity>0,"local illumination is a bounded downward spotlight without shadow maps");UnityEngine.Object.DestroyImmediate(lightObject);
                File.WriteAllText("Builds/Verification/tunnel-lighting.txt","PASS "+checks+" numeric ownership, fitted-height, metadata fallback, vertical isolation and light-budget checks. Native Standard/HD visual checks are separate.\n");
            }
            catch(Exception){throw;}
        }
    }
}
