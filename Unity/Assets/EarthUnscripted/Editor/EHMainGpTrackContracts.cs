// SOURCE PREPARATION ONLY: root must compile/run in inactive actual Unity.
// Disposable constructed poses/flags and timing observations are API contracts,
// never evidence of native driving, physical support, real lap pace or survey fit.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class EHMainGpTrackContracts
 {
  const string Source="/private/tmp/earth33-EI-main-gp-width/spielberg-gp-main-12m.json";
  const string SourceSha="a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71";
  const string Fingerprint="4f5f29e429ed750df7dacf72797d8fee8cf006042881475facbd0f999896912b";
  const double First=1102.7421875,Second=2845.213623046875;
  static int checks;static readonly JArray witnesses=new JArray();
  static void Need(bool value,string message){checks++;if(!value)throw new InvalidOperationException("EH main GP contract: "+message);}
  static string Sha(byte[] bytes){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
  static string Sha(string path)=>Sha(File.ReadAllBytes(path));
  static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
  static void Set(VehicleController car,string name,object value)=>typeof(VehicleController).GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(car,value);
  static void Pose(VehicleController car,Vector3 p,Quaternion q,Vector3 velocity,bool grounded=true)
  {
   Need(!Application.isPlaying&&car.gameObject.activeInHierarchy&&!car.enabled&&!car.Visual.enabled,"enabled actual Rigidbody actor, inactive scripts/nonplaying Editor");
   car.transform.SetPositionAndRotation(p,q);car.Body.position=p;car.Body.rotation=q;car.Body.linearVelocity=velocity;car.Body.angularVelocity=Vector3.zero;
   Set(car,"Grounded",grounded);Set(car,"Steering",0f);
   for(int i=0;i<4;i++){car.WheelGrounded[i]=grounded;car.ContactPoints[i]=p;car.ContactNormals[i]=Vector3.up;}
   Need((car.Body.position-p).sqrMagnitude<1e-8f&&(car.Body.linearVelocity-velocity).sqrMagnitude<1e-8f,"real Rigidbody constructed pose/velocity readback");
  }
  static RoutePath Prepare(GameObject parent,out GeoRegion region,out JObject raw)
  {
   var bytes=File.ReadAllBytes(Source);Need(Sha(bytes)==SourceSha,"exact separate EI source hash");raw=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
   Need((bool?)raw["preparedWidths"]==true,"EI explicitly preserves source width; no implicit 1.35 decoder inflation");
   region=(GeoRegion)typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{System.Text.Encoding.UTF8.GetString(bytes)});
   Need(raw["roads"] is JArray rawRoads&&rawRoads.Count==1&&region.roads.Length==1,"raw and actual decoded source each have one main raceway before finalizer");
   var sourceMain=region.roads[0];string sourceMainId=(string)raw["roads"][0]["id"];float sourceWidth=(float)raw["roads"][0]["width"],decodedWidth=sourceMain.width;
   Need(sourceMain.id==sourceMainId&&sourceMain.kind=="raceway"&&Mathf.Abs(sourceWidth-12)<.0001f&&Mathf.Abs(decodedWidth-12)<.0001f,"raw12m proxy remains actual decoded12m before supporting roads are added");
   var actor=new GameObject("EH actual cached decoder and geometry finalizer");actor.transform.SetParent(parent.transform,false);var world=actor.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);
   var route=world.Route;Need(route.IsClosed&&route.Points.Length==1078&&Mathf.Abs(route.Length-4309.10546875f)<.002f,"closed main route1078/actual native length");
   Need(RacingDriverV2.Fingerprint(route)==Fingerprint,"exact actual EI route fingerprint including width");
   Need(region.roads.Length==3&&ReferenceEquals(region.roads[0],sourceMain)&&region.roads.Count(r=>ReferenceEquals(r,sourceMain))==1&&region.roads.Count(r=>r.id==sourceMainId)==1&&Mathf.Abs(sourceMain.width-12)<.0001f,"main raceway reference/id/index0 retained exactly once at12m after legitimate supporting roads");
   var added=region.roads.Where(r=>!ReferenceEquals(r,sourceMain)).ToArray();
   Need(added.Length==2&&added.Select(r=>r.id).Distinct().Count()==2&&added.All(r=>r.kind=="service"),"exactly two distinct legitimate service roads added");
   var approach=added.SingleOrDefault(r=>r.id=="fictional-service-approach");var pit=added.SingleOrDefault(r=>r.id=="fictional-pit-lane");
   Need(approach!=null&&approach.start=="service-entry"&&approach.end=="service-forecourt"&&approach.points.Length==2&&Mathf.Abs(approach.width-5)<.0001f&&approach.limit==15&&region.HasServicePad,"WorldDataFinalizer legitimate garage approach retained");
   Need(pit!=null&&pit.start=="pit-entry"&&pit.end=="pit-exit"&&pit.points.Length==25&&Mathf.Abs(pit.width-7)<.0001f&&pit.limit==30&&pit.oneWay==1,"PitService legitimate pit lane retained");
   witnesses.Add(new JObject{["kind"]="source-versus-finalized-road-inventory",["rawSourceRoadCount"]=1,["actualDecodedRoadCountBeforeFinalizer"]=1,["finalizedRoadCount"]=region.roads.Length,["mainSourceRoadId"]=sourceMainId,["mainReferenceRetained"]=true,["rawMainWidthMetres"]=sourceWidth,["decodedMainWidthBeforeFinalizerMetres"]=decodedWidth,["finalizedMainWidthMetres"]=sourceMain.width,["roads"]=new JArray(region.roads.Select(r=>new JObject{["id"]=r.id,["kind"]=r.kind,["widthMetres"]=r.width,["pointCount"]=r.points.Length,["sourceMain"]=ReferenceEquals(r,sourceMain)})),["qualification"]="Production WorldDataFinalizer adds its existing fictional garage approach and PitService pit lane. These legitimate supporting roads are retained; source main remains12m. This is not surveyed pit geometry or physical support acceptance."});
   Need((route.Points[0]-route.Points[route.Points.Length-1]).sqrMagnitude<1e-8f,"exact source loop closure");
   for(int i=0;i<route.Points.Length;i++)Need((route.Points[i]-region.route[i]).sqrMagnitude<1e-8f,"actual route matches sporting paint source point "+i);
   witnesses.Add(new JObject{["kind"]="source",["path"]=Source,["sha256"]=SourceSha,["fingerprint"]=Fingerprint,["points"]=route.Points.Length,["nativeLengthMetres"]=route.Length,["rawSourceProxyWidthMetres"]=12,["actualDecodedWidthMetres"]=region.roads[0].width,["preparedWidths"]=true,["outerWhiteEdgeHalfExtentMetres"]=region.roads[0].width*.5f-.08f,["qualification"]="EI preserves supplied12m proxy; local surveyed widths/bank/camber/control line remain unverified. Prior EA16.2m implicit widening is distinct historical geometry."});
   return route;
  }
  static int Outside(CircuitTrackLimits.Observation o){int n=0;for(int i=0;i<4;i++)if(!o.Wheel(i).TouchesTrack)n++;return n;}
  static void ActualObservationSportingRule(RoutePath route,CircuitTrackLimits.Observation observation,int count)
  {
   var tracker=new LapTracker(route.Length);tracker.Reset(route.Length-.1f);Need(tracker.Tick(.01f,.1f,true,20,true)==LapEvent.Started,"actual-band sporting fixture armed");float at=.1f;
   for(int i=0;i<32;i++){at+=.1f;Need(tracker.Tick(.01f,at,!observation.AllFourOutside,10,true)!=LapEvent.Aborted,"actual-band sporting fixture does not skip a gate");}
   Need(tracker.Valid==(count<4),"actual "+count+" tyre-out observation feeds shared sporting rule after existing grace");
   if(count==4)Need(tracker.Reason=="Track limits","simultaneous four-out retains explicit invalidation reason");
  }
  static Vector3[] Quad(RoutePath route,int i)
  {
   var p=route.Region.route;var a=p[i];var b=p[i+1];var forward=(b-a).normalized;
   var before=i>0?(a-p[i-1]).normalized:(p[p.Length-1]-p[p.Length-2]).normalized;var after=i+2<p.Length?(p[i+2]-b).normalized:(p[1]-p[0]).normalized;
   var x=Vector3.Cross(Vector3.up,(before+forward).normalized).normalized;var y=Vector3.Cross(Vector3.up,(forward+after).normalized).normalized;
   x/=Mathf.Max(.65f,Vector3.Dot(x,Vector3.Cross(Vector3.up,forward).normalized));y/=Mathf.Max(.65f,Vector3.Dot(y,Vector3.Cross(Vector3.up,forward).normalized));
   float e=route.Region.roads[0].width*.5f-.08f;return new[]{a-x*e,a+x*e,b+y*e,b-y*e};
  }
  static void Geometry(RoutePath route,VehicleController car)
  {
   Need(car.PhysicalModelActive&&car.Metrics.Model==0,"actual physical Brook");
   Need(Mathf.Abs(car.Metrics.TyreWidthAt(0)-.225f)<1e-6f&&Mathf.Abs(car.Metrics.Wheelbase-2.72f)<1e-6f,"actual Brook wheel geometry");
   for(int i=0;i<route.Points.Length-1;i++)
   {
    float s=route.DistanceAtPoint(i);Pose(car,route.Points[i]+Vector3.up*.8f,route.Rotation(s),Vector3.zero);
    var o=CircuitTrackLimits.Observe(route,car);Need(o.Known&&!o.AllFourOutside,"full-route actual centerline known/legal sampled point "+i);
   }
   int chosen=-1;float smallest=float.PositiveInfinity;
   for(int i=12;i<route.Points.Length-13;i+=4)
   {
    var before=(route.Points[i]-route.Points[i-8]).normalized;var after=(route.Points[i+8]-route.Points[i]).normalized;float angle=Vector3.Angle(before,after);
    if(angle<smallest){smallest=angle;chosen=i;}
   }
   Need(chosen>=0&&smallest<2,"retained actual straight for finite boundary poses");
   var centre=(route.Points[chosen]+route.Points[chosen+1])*.5f+Vector3.up*.8f;
   var forward=route.Points[chosen+1]-route.Points[chosen];forward.y=0;forward.Normalize();var right=Vector3.Cross(Vector3.up,forward);var baseRotation=Quaternion.LookRotation(forward,Vector3.up);var quad=Quad(route,chosen);
   bool[] found=new bool[5];bool straddled=false;int poses=0;
   foreach(float yaw in new[]{0f,-15f,15f,-30f,30f})for(int k=0;k<=80;k++)
   {
    float offset=route.Region.roads[0].width*.5f-.08f-2+k*.05f;
    Pose(car,centre+right*offset,baseRotation*Quaternion.Euler(0,yaw,0),Vector3.zero);poses++;
    var o=CircuitTrackLimits.Observe(route,car);Need(o.Known,"actual straight boundary observations known");int n=Outside(o);
    Need(o.AllFourOutside==(n==4),"actual car only simultaneous4out triggers sporting violation");
    if(!found[n]){found[n]=true;ActualObservationSportingRule(route,o,n);witnesses.Add(new JObject{["kind"]="actual-car-boundary-pose",["sourceSegment"]=chosen,["lateralOffsetMetres"]=offset,["relativeYawDegrees"]=yaw,["outsideCount"]=n,["limits"]=CircuitTrackLimits.Json(o)});}
    for(int j=0;j<4&&!straddled;j++)
    {
     var w=o.Wheel(j);bool a=CircuitTrackLimits.BandTouchesQuad(w.First,w.First,quad[0],quad[1],quad[2],quad[3]);bool b=CircuitTrackLimits.BandTouchesQuad(w.Second,w.Second,quad[0],quad[1],quad[2],quad[3]);
     if(w.TouchesTrack&&a!=b){Need(!o.AllFourOutside,"actual line straddle is not simultaneous four-out");straddled=true;witnesses.Add(new JObject{["kind"]="actual-tyre-band-straddles-source-white-quad",["wheel"]=j,["limits"]=CircuitTrackLimits.Json(o)});}
    }
   }
   for(int n=0;n<5;n++)Need(found[n],"actual body poses include "+n+" tyres outside");Need(straddled,"actual finite tyre band straddles white edge and remains legal");
   Pose(car,centre,baseRotation,Vector3.zero,false);var airborne=CircuitTrackLimits.Observe(route,car);Need(airborne.Known&&!airborne.AllFourOutside,"actual airborne flags alone do not assert four-out");
   var unknown=CircuitTrackLimits.Observe(null,car);Need(!unknown.Known&&!unknown.AllFourOutside,"missing boundary cannot invent four-out");Need(!CircuitSession.CompletedLapIsClean(true,false,unknown.Known),"unknown boundary cannot certify clean record");
   witnesses.Add(new JObject{["kind"]="geometry-summary",["centerlineSamples"]=route.Points.Length-1,["constructedBoundaryPoses"]=poses,["straightSegment"]=chosen,["straightAngleDegrees"]=smallest,["bodyPoseFixtureOnly"]=true,["physicalSupportAccepted"]=false});
  }
  static TrackTimingRun NativeLap(RoutePath route,TrackTimingLayout layout,TrackTimingBook book,bool invalidate)
  {
   int steps=Mathf.CeilToInt(route.Length/5);float distance=route.Length/steps,dt=distance/50,start=distance*.5f;var tracker=new LapTracker(route.Length);tracker.Reset(route.Length-start);
   Need(tracker.Tick(dt,start,true,50,true)==LapEvent.Started,"actual native tracker crosses constructed start");
   var display=new TrackTimingRun(layout,book,"STIG","EI-full-Brook-constructed-API-fixture");display.Start(start,tracker.Elapsed);
   LapEvent last=LapEvent.None;
   for(int i=1;i<=steps;i++)
   {
    if(invalidate&&i==steps/3)tracker.Invalidate("EH deliberately invalid constructed lap");
    float p=i==steps?start:start+i*distance;last=tracker.Tick(dt,p,true,50,true);Need(last!=LapEvent.Aborted,"constructed full course retains all native gates");
    if(last!=LapEvent.Finished)display.Observe(p,tracker.Elapsed,tracker.Valid);
   }
   Need(last==LapEvent.Finished&&tracker.CompletedLaps==1,"all24native gates finish constructed lap");
   display.Complete(tracker.LastTime,tracker.LastValid);Need(display.LastValid==!invalidate,"display follows actual native validity");
   Need(display.CompletedMain==3&&display.CompletedSub==18,"real main layout completed3mains10subs");
   if(!invalidate)
   {
    double previous=0;for(int i=0;i<3;i++){Need(Math.Abs(display.MainSeconds[i]-(layout.MainEnds[i]-previous)/50)<.0001,"actual FIA-relative boundary interpolated "+i);previous=layout.MainEnds[i];}
    Need(Math.Abs(display.LastLap-route.Length/50)<.0001,"native crossing interpolation retains constructed clock");
   }
   witnesses.Add(new JObject{["kind"]="constructed-full-native-tracker-and-display",["deliberatelyInvalid"]=invalidate,["lastTimeSeconds"]=tracker.LastTime,["lastValid"]=tracker.LastValid,["mainSeconds"]=new JArray(display.MainSeconds),["subSeconds"]=new JArray(display.SubSeconds),["nativeDrivingEvidence"]=false});return display;
  }
  static void Timing(RoutePath route)
  {
   var layout=TrackTimingLayouts.ForCircuit(route);Need(layout.Identity.Contains(Fingerprint)&&layout.Identity.Contains("FIA2025-main-route-12m-apex-projection-v3"),"exact corrected fingerprint gets corrected approximate main sectors");
   Need(Math.Abs(layout.MainEnds[0]-First)<.00001&&Math.Abs(layout.MainEnds[1]-Second)<.00001&&Math.Abs(layout.MainEnds[2]-route.Length)<.00001,"actual main boundaries");
   Need(layout.SubEnds.Length==18&&layout.SubProvenance.Contains("synthetic"),"18synthetic subdivisions explicitly labelled");
   double previous=0;for(int i=0;i<10;i++){Need(layout.SubEnds[i]>previous,"ordered sub boundary "+i);previous=layout.SubEnds[i];}
   for(int main=0;main<3;main++)
   {
    int[] indices=Enumerable.Range(0,10).Where(i=>layout.SubMain[i]==main).ToArray();Need(indices.Length>0,"each main has sub sectors");double start=main==0?0:layout.MainEnds[main-1];double step=(layout.MainEnds[main]-start)/indices.Length;
    for(int n=0;n<indices.Length;n++)Need(Math.Abs(layout.SubEnds[indices[n]]-(start+step*(n+1)))<1e-8,"even subdivisions within main "+main);
   }
   var book=new TrackTimingBook();var valid=NativeLap(route,layout,book,false);double best=valid.BestLap;var invalid=NativeLap(route,layout,book,true);
   Need(!invalid.LastValid&&Math.Abs(invalid.BestLap-best)<1e-8&&Math.Abs(invalid.SessionBestLap-best)<1e-8,"invalid actual tracker time retained without replacing valid best");
   var unknown=new TrackTimingRun(layout,book,"STIG","EI-full-Brook-constructed-API-fixture");unknown.Start(0);for(double p=25;p<layout.Length;p+=25)unknown.Observe(p,p/50,false);unknown.Complete(layout.Length/50,false);Need(!unknown.LastValid&&unknown.BestLap==best,"unknown/unverified run never becomes best");
   Need(TimingContracts.Main()==0&&ReferenceContracts.Main()==0,"existing generic LED and reference contracts preserved");DHTrackLimitContracts.Run();int dto=DSCompletedLapContracts.Run();int token=LapProjectionContinuityContracts.Run();witnesses.Add(new JObject{["kind"]="existing-generic-contracts",["completedLapDtoChecks"]=dto,["tokenChecks"]=token,["scope"]="Existing generic/legacy contracts run as themselves, not relabelled corrected geometry or native driving"});
  }
  static LapProjectionContinuity Pair(RoutePath route,VehicleController car,Vector3 a,Vector3 b,Quaternion rotation,bool grounded,bool pit,float mapOffset,float dt,out JObject diagnostic)
  {
   var state=new CircuitProjectionContinuity.State();var velocity=(b-a)/.01f;Pose(car,a,rotation,velocity,grounded);float from=route.Closest(a,out _,out _);var prime=state.Observe(route,car,from,from+mapOffset,pit,dt,out _);Need(!prime.Qualified,"first newroute observation cannot invent continuity token");
   Pose(car,b,rotation,velocity,grounded);float to=route.Closest(b,out _,out _);return state.Observe(route,car,to,to+mapOffset,pit,dt,out diagnostic);
  }
  static void CorruptedStationGuards(RoutePath route,VehicleController car)
  {
   // Deliberately corrupt only the producer station in a disposable negative fixture;
   // actual body stays still on the new course. No false positive geometry is asserted.
   var p=route.Points[20]+Vector3.up*.8f;var q=route.Rotation(route.DistanceAtPoint(20));
   foreach(string kind in new[]{"unsupported","pit","mapped","clock","ordinary-corruption"})
   {
    bool grounded=kind!="unsupported",pit=kind=="pit";float dt=kind=="clock"?.2f:.01f,offset=kind=="mapped"?1:0;
    Pose(car,p,q,Vector3.zero,grounded);float raw=route.Closest(p,out _,out _);var state=new CircuitProjectionContinuity.State();
    Need(!state.Observe(route,car,raw,raw+offset,pit,dt,out _).Qualified,"corrupt-station negative still primes without proof");
    var proof=state.Observe(route,car,raw+10,raw+10+offset,pit,dt,out var diagnostic);Need(!proof.Qualified&&diagnostic!=null,"actualnewroute corrupted station cannot qualify "+kind);
    string reason=diagnostic["reason"]?.ToString();
    if(kind=="unsupported")Need(reason=="unsupported_endpoint","newroute unsupported guard reached before geometry");
    if(kind=="pit"||kind=="mapped")Need(reason=="pit_mapping_or_main_station_mismatch","newroute pit/station guard reached before geometry");
    if(kind=="clock")Need(reason=="invalid_clock_step","newroute invalid clock guard reached before geometry");
    witnesses.Add(new JObject{["kind"]="deliberately-corrupt-station-negative",["case"]=kind,["diagnostic"]=diagnostic,["nativeDrivingEvidence"]=false});
   }
  }
  static void Projection(RoutePath route,VehicleController car)
  {
   CorruptedStationGuards(route,car);var ranked=new List<Tuple<int,float>>();for(int i=1;i<route.Points.Length-2;i++)
   {var a=route.Points[i]-route.Points[i-1];var b=route.Points[i+1]-route.Points[i];a.y=b.y=0;float angle=Vector3.Angle(a,b);if(angle>1&&angle<85)ranked.Add(Tuple.Create(i,angle));}
   Need(ranked.Count>0,"actual new route has local acute-turn probes");int probes=0,large=0,qualified=0;float maxDelta=0;JObject chosen=null;
   foreach(var turn in ranked.OrderByDescending(x=>x.Item2).Take(8))
   {
    int i=turn.Item1;var v=route.Points[i];var u=v-route.Points[i-1];var w=route.Points[i+1]-v;u.y=w.y=0;u.Normalize();w.Normalize();float cross=u.x*w.z-u.z*w.x;var direction=(u+w).normalized;var inner=(Vector3.Cross(Vector3.up,u)+Vector3.Cross(Vector3.up,w)).normalized*(-Mathf.Sign(cross));var rotation=Quaternion.LookRotation(direction,Vector3.up);
    foreach(float radius in new[]{2f,3.5f,5f,6f})
    {
     var centre=v+inner*radius+Vector3.up*.8f;var a=centre-direction*.1f;var b=centre+direction*.1f;float from=route.Closest(a,out _,out _),to=route.Closest(b,out _,out _);float delta=to-from;maxDelta=Mathf.Max(maxDelta,delta);probes++;
     var proof=Pair(route,car,a,b,rotation,true,false,0,.01f,out var diagnostic);if(delta>3)large++;
     if(proof.Qualified)
     {
      qualified++;if(chosen==null)chosen=new JObject{["vertex"]=i,["turnDegrees"]=turn.Item2,["radiusMetres"]=radius,["a"]=XYZ(a),["b"]=XYZ(b),["diagnostic"]=diagnostic};
      Need(delta>3&&diagnostic!=null&&(bool?)diagnostic["qualified"]==true,"actual local proof is attributable and bounded");
      Need(!Pair(route,car,a,b,rotation,false,false,0,.01f,out var unsupported).Qualified&&unsupported?["reason"]?.ToString()=="unsupported_endpoint","same actual switch refuses unsupported endpoints");
      Need(!Pair(route,car,a,b,rotation,true,true,0,.01f,out var pit).Qualified&&pit?["reason"]?.ToString()=="pit_mapping_or_main_station_mismatch","same actual switch refuses pit mapping");
      Need(!Pair(route,car,a,b,rotation,true,false,1,.01f,out var mismatch).Qualified&&mismatch?["reason"]?.ToString()=="pit_mapping_or_main_station_mismatch","same actual switch refuses mapped-station mismatch");
      Need(!Pair(route,car,a,b,rotation,true,false,0,.2f,out var badClock).Qualified&&badClock?["reason"]?.ToString()=="invalid_clock_step","same actual switch refuses invalid clock");
      Need(!Pair(route,car,b,a,rotation,true,false,0,.01f,out _).Qualified,"reverse actual switch cannot qualify");
     }
    }
   }
   witnesses.Add(new JObject{["kind"]="newroute-bounded-projection-probes",["constructedPairs"]=probes,["rawLargeJumps"]=large,["qualifiedLocalSwitches"]=qualified,["maximumForwardStationJumpMetres"]=maxDelta,["firstQualified"]=chosen,["positiveActualGeometryEstablished"]=qualified>0,["scope"]="Top8 actual acute vertices x4 declared inner offsets; no oldDS pose transplant. Absence of positive is explicitly inconclusive, not a disabled guard, passed native chicane or learner plateau."});
  }
  public static JObject RunContracts()
  {
   checks=0;witnesses.Clear();Need(!Application.isPlaying,"inactive actual Unity only");Need(!CircuitReplacementArt.Enabled,"actual mapped paint prerequisite");Need(UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"no user GameSession");
   var root=new GameObject("EH inactive exact EI mainGP world");root.SetActive(false);var actor=new GameObject("EH disposable actual Brook Rigidbody");actor.SetActive(false);
   try
   {
    var route=Prepare(root,out var region,out var raw);actor.AddComponent<Rigidbody>();var car=actor.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(car,null);var visual=actor.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;car.enabled=false;visual.enabled=false;actor.SetActive(true);
    // Pure disposable setup transactions only: no PlayerProfile, save, purchase UI or earned credits claim.
    var garage=GarageRules.CreateDefault();int credits=8520;for(int part=0;part<6;part++)for(int level=0;level<3;level++){var tx=GarageRules.Upgrade(garage,credits,part);Need(tx!=null,"actual six-part fully-upgraded geometry fixture transaction");garage=tx.Garage;credits=tx.Credits;}Need(credits==1200,"explicit7320 fixture upgrades leave1200");car.ApplyTuning(garage.Active);
    witnesses.Add(new JObject{["kind"]="disposable-car-setup",["car"]="Brook",["tune"]="all-six-level3",["colour"]="red",["upgradeGrant"] =8520,["upgradeCost"]=7320,["remainingFixtureCredits"]=credits,["paidGarageUiOrCareerAccepted"]=false});
    Geometry(route,car);Timing(route);Projection(route,car);
    return new JObject{["status"]="passed",["checks"]=checks,["sourceSha256"]=SourceSha,["routeFingerprint"]=Fingerprint,["witnesses"]=witnesses.DeepClone(),["nativeAccepted"]=false,["physicalSupportAccepted"]=false,["scope"]="Inactive actual cached-source/finalizer and constructed actual-car sporting-band/API/timing contracts. No simulation, input driving, support acceptance, lap pace, learning, performance or real survey qualification."};
   }
   finally{UnityEngine.Object.DestroyImmediate(actor);UnityEngine.Object.DestroyImmediate(root);}
  }
  public static void Run()
  {
   var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthUnscriptedMainGpTrackReceipt");if(i<0||i+1>=args.Length||!Path.IsPathRooted(args[i+1])||File.Exists(args[i+1]))throw new InvalidOperationException("Fresh absolute EH receipt required");string path=args[i+1];JObject r;int code=1;
   try{r=RunContracts();code=0;}catch(Exception e){if(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;Debug.LogException(e);r=new JObject{["status"]="failed",["checks"]=checks,["error"]=e.ToString(),["witnesses"]=witnesses.DeepClone(),["nativeAccepted"]=false};}
   r["unityVersion"]=Application.unityVersion;r["runtimeAssemblySha256"]=Sha(typeof(VehicleController).Assembly.Location);r["editorAssemblySha256"]=Sha(typeof(EHMainGpTrackContracts).Assembly.Location);r["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(path,r.ToString());EditorApplication.Exit(code);
  }
 }
}
