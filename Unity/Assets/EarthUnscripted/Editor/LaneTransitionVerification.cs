using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
 public static class LaneTransitionVerification
 {
  const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
  static int checks;
  static void Check(bool good,string label){if(!good)throw new InvalidOperationException("LANE TRANSITION FAIL "+label);checks++;}
  static void Near(float a,float b,string label,float tolerance=.001f)=>Check(Mathf.Abs(a-b)<tolerance,label+" "+a+" versus "+b);
  static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,F).Invoke(target,args);
  static Native.Feature Feature(bool left,bool drop=false,bool grade=false)
  {
   float[] Edges(float t)
   {if(drop)t=1-t;return left?new[]{-3-3*t,-3f,0,3}:new[]{-3f,0,3,3+3*t};}
   var sections=new[]{0f,.15625f,.5f,.84375f,1f}.Select((t,i)=>new RoadLaneSection{station=1000+i*25,laneEdges=Edges(t),pavedLeft=Edges(t)[0]-.5f,pavedRight=Edges(t)[3]+.5f,source="independent known lane boundaries"}).ToArray();
   return new Native.Feature{id="lane-test",sourceId="lane-test",category="road",kind="primary",width=13,travelWidth=9,laneCount=3,oneway=true,shoulderLeft=.5f,shoulderRight=.5f,points=new[]{new Vector3(0,700,0),new Vector3(0,grade?710:700,100)},sourceStations=new[]{1000f,1100},sourceLength=1200,laneSections=sections,laneDirections=new[]{1,1,1},laneThroughMap=left?new[]{-1,0,1}:new[]{0,1,-1},sourceNodeIds=new[]{"osm:10","osm:11"},controls=Array.Empty<Native.Control>()};
  }
  static GeoRoad Road(Native.Feature f)=>new GeoRoad{id=f.id,kind=f.kind,width=f.width,NativeTravelWidth=f.travelWidth,oneWay=f.oneway?1:0,points=f.points,NativeLaneSections=f.laneSections,NativeLaneStations=f.sourceStations,NativeLaneDirections=f.laneDirections,NativeLaneThroughMap=f.laneThroughMap,start="osm:10",end="osm:11",length=Vector3.Distance(f.points[0],f.points[f.points.Length-1])};
  static object Batch(string name)
  {var t=typeof(Native).GetNestedType("Batch",F);return Activator.CreateInstance(t,F,null,new object[]{name,null,false},null);}
  static Vector3[] Vertices(object b)=>((IReadOnlyList<Vector3>)b.GetType().GetProperty("Vertices",F).GetValue(b)).ToArray();
  static int[] Indices(object b)=>((IReadOnlyList<int>)b.GetType().GetProperty("Indices",F).GetValue(b)).ToArray();
  sealed class Fixture:IDisposable
  {
   public readonly GameObject Root;public readonly Native World;public readonly Native.Map Map;public readonly GeoRegion Region;
   public Fixture(Native.Feature feature)
   {
    Root=new GameObject("Exact lane transition mesh fixture");World=Root.AddComponent<Native>();World.enabled=false;
    Map=new Native.Map{minX=-768,minZ=-768,maxX=768,maxZ=768,coreMinX=-768,coreMinZ=-768,coreMaxX=768,coreMaxZ=768,tileX=0,tileZ=0,nx=2,nz=2,gridStep=1536,heights=new[]{700f,700,700,700},features=new[]{feature},buildings=Array.Empty<Native.Building>(),trees=Array.Empty<Native.TreeSeed>(),routes=Array.Empty<Native.DriveRoute>(),frame=new Native.FrameInfo{traffic_side="left",country_code="GB"}};
    typeof(Native).GetField("workingMap",F).SetValue(World,Map);typeof(Native).GetField("ready",F).SetValue(World,true);
    var areas=(Dictionary<Vector2Int,Native.Map>)typeof(Native).GetField("areas",F).GetValue(World);for(int z=-1;z<=0;z++)for(int x=-1;x<=0;x++)areas.Add(new Vector2Int(x,z),Map);
    Call(World,"IndexMap",Map);
    Region=new GeoRegion{preparedWidths=true,roads=new[]{Road(feature)},waters=Array.Empty<GeoWater>(),railways=Array.Empty<GeoRailway>(),buildings=Array.Empty<GeoBuilding>(),route=feature.points,minX=-768,minZ=-768,width=1536,depth=1536,nx=2,nz=2,heights=new[]{700f,700,700,700}};typeof(GeoRegion).GetField("NativeWorld",F).SetValue(Region,World);Region.RebuildRenderQueryIndexesOnly(true);
   }
   public void Dispose(){Geometry.ReleaseMeshes(Root);UnityEngine.Object.DestroyImmediate(Root);Physics.SyncTransforms();}
  }
  static void PhysicalRibbon(bool left,bool drop)
  {
   var feature=Feature(left,drop,true);using(var f=new Fixture(feature))
   {
    var asphalt=Batch("Road asphalt");var verge=Batch("Road shoulders");var paint=Batch("Road markings");
    foreach(var ignored in (IEnumerable<bool>)Call(f.World,"RoadSurfaceRows",asphalt,verge,paint,feature,feature.points[0],feature.points[feature.points.Length-1],Vector3.right,Vector3.right,0f)){}
    var mesh=new Mesh();mesh.vertices=Vertices(asphalt);mesh.triangles=Indices(asphalt);mesh.RecalculateBounds();var root=new GameObject("Road asphalt");root.transform.SetParent(f.Root.transform,false);var collider=root.AddComponent<MeshCollider>();collider.sharedMesh=mesh;Physics.SyncTransforms();
    try
    {
     foreach(float station in new[]{1f,12.5f,25,37.5f,50,62.5f,75,87.5f,99})
     {
      var s=LaneProfile.AtLocal(feature,station);float y=700+station*.1f;
      bool Hit(float x)=>collider.Raycast(new Ray(new Vector3(x,y+2,station),Vector3.down),out var hit,4)&&Mathf.Abs(hit.point.y-y)<.002f;
      Check(Hit(s.PavedLeft+.025f)&&Hit(s.PavedRight-.025f),"actual graded asphalt includes exact taper edges");
      Check(!Hit(s.PavedLeft-.025f)&&!Hit(s.PavedRight+.025f),"actual taper excludes unpaved margins");
      foreach(int side in new[]{-1,1})
      {f.Region.drivingSide=side;float distance=station*Mathf.Sqrt(1.01f);var centre=f.Region.RoadPoint(f.Region.roads[0],distance,out var forward);var guide=f.Region.DrivingLanePoint(f.Region.roads[0],centre,forward,out _);Near(guide.x,side<0?-1.5f:1.5f,"continuing guide never recentres through add/drop");Check(Hit(guide.x),"lane guide has real asphalt support");}
      var projection=f.Region.ProjectRoadForVehicle(new Vector3(s.PavedCentre,y+.5f,station),y);Near(projection.SurfaceHeight,y,"lateral profile change preserves exact source road grade",.002f);Near(projection.Source.Width,s.PavedWidth,"vehicle projection uses local paved width");Near(projection.Source.Point.x,s.PavedCentre,"vehicle projection uses displaced paved centre");
      var absent=f.Region.ProjectRoadForVehicle(new Vector3(s.PavedLeft-.05f,y+.5f,station),y);Check(absent.EdgeDistance>0,"unpaved island/verge is not broad-phase asphalt");
     }
     Check(Vertices(paint).Length>0,"profile lane paint emitted");
     foreach(var vertex in Vertices(paint)){var section=LaneProfile.At(feature,vertex);Check(vertex.x>=section.Left-.2f&&vertex.x<=section.Right+.2f,"lane paint stays inside running envelope");}
    }
    finally{UnityEngine.Object.DestroyImmediate(mesh);}
   }
  }
  static void LevelsAndHalos()
  {
   var refine=Feature(true,false,true);Near(LaneProfile.SourceStation(refine,37.5f),1037.5f,"pre-refinement cached source phase");var originalPoints=refine.points;Check(LaneProfile.RefineFeature(refine)&&refine.points.Length==5,"source section knots force exact structure/mesh rows");Check(refine.sourceNodeIds[0]=="osm:10"&&refine.sourceNodeIds[4]=="osm:11"&&refine.sourceNodeIds.Skip(1).Take(3).All(n=>n.StartsWith("lane-profile:",StringComparison.Ordinal)),"original topology preserved and inserted rows never become junctions");for(int i=0;i<refine.points.Length;i++)Near(refine.points[i].y,700+(refine.sourceStations[i]-1000)*.1f,"refinement preserves fitted grade");Near(LaneProfile.SourceStation(refine,37.5f),1037.5f,"post-refinement cache follows replacement source arrays");var refinedPoints=refine.points;Check(!LaneProfile.RefineFeature(refine)&&ReferenceEquals(refinedPoints,refine.points),"profile refinement is idempotent");var untouched=Feature(false);untouched.laneSections=null;var untouchedPoints=untouched.points;Check(!LaneProfile.RefineFeature(untouched)&&ReferenceEquals(untouchedPoints,untouched.points),"legacy source arrays not replaced");
   var replaced=Feature(true);Near(LaneProfile.SourceStation(replaced,50),1050,"initial cached source map");replaced.sourceStations=new[]{2000f,2200};Near(LaneProfile.SourceStation(replaced,50),2100,"equal-length source-station replacement invalidates cache");replaced.points=new[]{new Vector3(0,700,0),new Vector3(0,700,200)};Near(LaneProfile.SourceStation(replaced,50),2050,"equal-length geometry replacement invalidates cache");
   var cachedRoad=Road(Feature(true));Near(LaneProfile.GeoSourceStation(cachedRoad,50),1050,"initial road station cache");cachedRoad.NativeLaneStations=new[]{2000f,2200};Near(LaneProfile.GeoSourceStation(cachedRoad,50),2100,"road station-array replacement invalidates cache");cachedRoad.points=new[]{new Vector3(0,700,0),new Vector3(0,700,200)};Near(LaneProfile.GeoSourceStation(cachedRoad,50),2050,"road geometry-array replacement invalidates cache");
   var full=Feature(true,false,true);var road=Road(full);float at=road.length*.5f;Near(LaneProfile.GeoSourceStation(road,at),1050,"3D grade maps to original XZ station");
   var halo=Road(full);halo.points=new[]{Vector3.Lerp(full.points[0],full.points[1],.25f),Vector3.Lerp(full.points[0],full.points[1],.75f)};halo.NativeLaneStations=new[]{1025f,1075};halo.length=Vector3.Distance(halo.points[0],halo.points[1]);
   Near(LaneProfile.At(road,at).PavedLeft,LaneProfile.At(halo,halo.length*.5f).PavedLeft,"graded halo clip does not restart taper phase");
   foreach(int side in new[]{-1,1})foreach(int direction in new[]{-1,1})
   {
    var f=Feature(true);f.oneway=false;f.laneSections=new[]{new RoadLaneSection{station=1000,laneEdges=new[]{-3f,-3,0,3,3},pavedLeft=-3.5f,pavedRight=3.5f},new RoadLaneSection{station=1100,laneEdges=new[]{-6f,-3,0,3,6},pavedLeft=-6.5f,pavedRight=6.5f}};f.laneThroughMap=new[]{-1,0,1,-1};f.laneDirections=side<0?new[]{1,1,-1,-1}:new[]{-1,-1,1,1};var r=Road(f);
    Near(LaneProfile.LaneCentre(r,0,direction,side),1.5f*side*direction,"correct directional through lane before balanced taper");Near(LaneProfile.LaneCentre(r,r.length,direction,side),1.5f*side*direction,"correct directional through lane after balanced taper");
   }
   // Shared centre-turn lane remains available as geometry but is not selected
   // as a continuing ordinary forward or reverse lane.
   var shared=Road(Feature(false));shared.oneWay=0;shared.NativeLaneSections=new[]{new RoadLaneSection{station=1000,laneEdges=new[]{-4.5f,-1.5f,1.5f,4.5f},pavedLeft=-5,pavedRight=5}};shared.NativeLaneDirections=new[]{1,0,-1};shared.NativeLaneThroughMap=new[]{0,-1,1};Near(LaneProfile.LaneCentre(shared,0,1,-1),-3,"forward avoids shared centre turn lane");Near(LaneProfile.LaneCentre(shared,0,-1,-1),3,"reverse avoids shared centre turn lane");
  }
  static void Structures()
  {
   var feature=Feature(true);feature.bridge=true;using(var f=new Fixture(feature))
   {
    var batch=Batch("Bridge envelope");Call(f.World,"BridgeDeckBox",batch,feature,feature.points[0],feature.points[feature.points.Length-1],Vector3.right,Vector3.right,feature.width*.5f+.12f,-.5f,-.025f);
    var vertices=Vertices(batch);foreach(var vertex in vertices){var section=LaneProfile.At(feature,vertex);Check(vertex.x>=section.PavedLeft-.121f&&vertex.x<=section.PavedRight+.121f,"bridge deck follows exact asymmetric section");}
    Check(vertices.Any(v=>Mathf.Abs(v.x-(-3.62f))<.001f)&&vertices.Any(v=>Mathf.Abs(v.x-(-6.62f))<.001f),"bridge begins and ends at different exact widths");
   }
   feature=Feature(true);feature.tunnel=true;feature.tunnelClearance=5;feature.signLighting="yes";feature.tunnelStartStation=1000;feature.tunnelSourceLength=1200;using(var f=new Fixture(feature))
   {
    var batch=Batch("Tunnel envelope");Call(f.World,"TunnelLining",batch,feature,feature.points[0],feature.points[feature.points.Length-1],Vector3.right,Vector3.right,feature.width*.5f+.8f,5f,true);
    foreach(var vertex in Vertices(batch)){var section=LaneProfile.At(feature,vertex);Check(vertex.x>=section.PavedLeft-.801f&&vertex.x<=section.PavedRight+.801f,"tunnel walls/roof/floor stay on profile");}
    var layout=new TunnelLightingLayout(new[]{f.Map});var lamps=new List<TunnelLightingLayout.Fixture>();layout.Nearby(new Vector3(0,705,50),300,lamps,512);Check(lamps.Count>0,"profiled bore retains light fixtures");foreach(var lamp in lamps){var section=LaneProfile.At(feature,lamp.position);Check(lamp.position.x>=section.PavedLeft-.41f&&lamp.position.x<=section.PavedRight+.41f,"tunnel lamp follows local bore width");}
   }
  }
  static void Shoulders()
  {
   foreach(bool profile in new[]{false,true})
   {
    var feature=Feature(false);feature.travelWidth=3.4f;feature.width=9.4f;feature.laneCount=1;feature.shoulderLeft=0;feature.shoulderRight=3;feature.roadCentreOffset=1.5f;
    feature.laneSections=profile?new[]{new RoadLaneSection{station=1000,laneEdges=new[]{-1.7f,1.7f},pavedLeft=-1.7f,pavedRight=4.7f},new RoadLaneSection{station=1100,laneEdges=new[]{-1.7f,1.7f},pavedLeft=-1.7f,pavedRight=4.7f}}:null;feature.laneDirections=new[]{1};feature.laneThroughMap=new[]{0};
    using(var f=new Fixture(feature))
    {
     var asphalt=Batch("Road asphalt");var verge=Batch("Road shoulders");var paint=Batch("Road markings");
     foreach(var ignored in (IEnumerable<bool>)Call(f.World,"RoadSurfaceRows",asphalt,verge,paint,feature,feature.points[0],feature.points[feature.points.Length-1],Vector3.right,Vector3.right,0f)){}
     var vertices=Vertices(asphalt);Check(vertices.Any(v=>Mathf.Abs(v.x-4.7f)<.001f)&&vertices.Any(v=>Mathf.Abs(v.x+1.7f)<.001f),"hard shoulder extends asphalt without recentering the running lane");
     var markings=Vertices(paint);Check(markings.Length>0,"single running lane with shoulder has a solid boundary line");foreach(var point in markings)Check(Mathf.Abs(point.x)<1.76f,"shoulder is outside all running-lane paint");
     if(profile)Near(LaneProfile.LaneCentre(f.Region.roads[0],0,1,-1),0,"traffic never uses shoulder as a running lane");
    }
   }
  }
  static void Legacy()
  {
   var f=Feature(false);f.laneSections=null;Check(!LaneProfile.Has(f),"legacy feature keeps scalar geometry path");Near(LaneProfile.WidthAt(f,Vector3.zero),f.width,"legacy width unchanged");Near(LaneProfile.CentreAt(f,Vector3.zero),f.roadCentreOffset,"legacy centre offset unchanged");
  }
  public static void Run(){checks=0;foreach(bool left in new[]{false,true})foreach(bool drop in new[]{false,true})PhysicalRibbon(left,drop);LevelsAndHalos();Structures();Shoulders();Legacy();Debug.Log("LANE_TRANSITION_PASS "+checks+" actual asphalt collider, grade/halo phase, through guidance, exact envelopes and legacy dispatch; native acceptance pending");}
  public static void BatchRun(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
 }
}
