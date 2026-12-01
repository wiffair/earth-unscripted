using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor {
// Inactive numerical fixtures only. Never loads a career, starts a session,
// simulates physics or substitutes these observations for a native lap.
public static class StigAdaptiveVerification {
 static void Set(object owner,string property,object value)=>owner.GetType().GetProperty(property,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(owner,value);
 public static void Run(){
  if(Application.isPlaying)throw new Exception("Private non-playing Editor required");
  ContinuousGripStateCases.Main();
  int checks=0;var evidence=new JArray();void Check(bool yes,string label){if(!yes)throw new Exception("Stig adaptive fixture:"+label);checks++;evidence.Add(label);}
  string old=PlayerProfile.StorageOverride;GameObject root=null;
  try {
   PlayerProfile.StorageOverride="/private/tmp/earth33-BH-unused-profile-"+Guid.NewGuid().ToString("N")+".json";
   root=new GameObject("Inactive private Stig numerical fixture");root.SetActive(false);
   var session=root.AddComponent<GameSession>();var carObject=new GameObject("Inactive private stock Brook");carObject.SetActive(false);carObject.transform.SetParent(root.transform);
   var car=carObject.AddComponent<VehicleController>();var body=carObject.GetComponent<Rigidbody>();body.mass=1350;Set(car,"Body",body);
   var input=carObject.AddComponent<DriverInput>();car.Input=input;Set(session,"Car",car);Set(session,"Input",input);Set(session,"Profile",new PlayerProfile());input.Profile=session.Profile;
   typeof(GameSession).GetMethod("AddBootCollider",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{carObject,false});var visual=carObject.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;car.ApplyTuning(session.Profile.garage.Active);Check(car.PhysicalModelActive&&car.PhysicalTrackDriverSupported,"actual supported physical Brook initialized before current driver verification");
   string raw=File.ReadAllText("/local-archive/Documents/Codex/Car Game/Parallel Development/Tracks and Race Car/SourceNext/Data/CircuitProgramme/ElevationCandidates/AdmissionEvidence/SpielbergALS2023/spielberg.json");
   var region=WorldSnapshotCodec.DecodeBootSource(raw,out _);region.Prepare();var route=new RoutePath(region);var driver=new StigLapControl();driver.BeginLap(session,route,true,0);var proof=driver.ExportLineProof();var points=(JArray)proof["samples"];
   StigTraceAdviceVerification.Run();
   StigBriefingVerification.Run(session,route);
   var instructorEvidence=StigInstructorVerification.Run(session,route);
   File.WriteAllText("/private/tmp/earth33-BK-instructor-verification.json",instructorEvidence.ToString());
   var trajectoryEvidence=RacingTrajectoryVerification.Run(session,route);
   File.WriteAllText("/private/tmp/earth33-BL-trajectory-verification.json",trajectoryEvidence.ToString());
   var driverEvidence=RacingDriverV2Verification.Run(session,route);
   File.WriteAllText("/private/tmp/earth33-BL-driver-verification.json",driverEvidence.ToString());
   var checkpointEvidence=StigCheckpointVerification.RunCheckpointCases(session,route);
   File.WriteAllText("/private/tmp/earth33-BI-checkpoint-verification.json",checkpointEvidence.ToString());
   Check(points.Count==1082&&driver.PlannedLapLength>route.Length*.95&&driver.PlannedLapLength<route.Length*1.05,"complete bounded source-ordered line");
   Vector3 P(int j){var p=points[(j+points.Count)%points.Count];return new Vector3((float)p[0],(float)p[1],(float)p[2]);}
   float maxCurve=0,step=route.Length/points.Count;
   for(int j=0;j<points.Count;j++){
    var p=P(j);Check(!float.IsNaN(p.x)&&!float.IsInfinity(p.x)&&RuntimeQaSilverstoneComparison.CircuitPavement(route,p,out _),"admitted finite point"+j);
    var a=P(j)-P(j-1);var b=P(j+1)-P(j);a.y=b.y=0;float den=a.magnitude*b.magnitude*(a+b).magnitude;if(den>.01f)maxCurve=Mathf.Max(maxCurve,Mathf.Abs(2*Vector3.Cross(a,b).y/den));
   }
   Check(maxCurve<.20f,"global curvature improves beyond retained BG.24316");
   var entries=new JArray();foreach(float peak in new[]{331.8f,1291.4f,2103f,3658.2f}){
    int j=Mathf.RoundToInt((peak-40)/step);float at=j*step;var rr=Vector3.Cross(Vector3.up,route.PlanarForward(at));float off=Vector3.Dot(P(j)-route.At(at),rr);Check(off<-1,"right corner has outside entry at"+peak);entries.Add(new JObject{["sourceCornerMetres"]=peak,["entrySourceMetres"]=at,["outsideOffsetMetres"]=off});
   }
   int sample=150;var position=P(sample)+Vector3.up*.5f;var forward=(P(sample+1)-P(sample)).normalized;
   car.transform.SetPositionAndRotation(position,Quaternion.LookRotation(forward));body.position=position;body.rotation=car.transform.rotation;body.linearVelocity=forward*10;for(int j=0;j<4;j++)car.WheelGrounded[j]=true;
   var dry=driver.Step(session,route,sample*step,.02f);string shape=driver.ExportLineProof()["corners"].ToString();
   car.SurfaceWetness=1;car.Grip=.62f;var wet=driver.Step(session,route,sample*step,.02f);
   Check((float)wet.Diagnostic["learnedGrip"]<=.62001f&&wet.TargetMps<=dry.TargetMps+.01f,"wet grip loss changes commands immediately");
   car.SurfaceWetness=0;car.Grip=1;var dryAgain=driver.Step(session,route,sample*step,.02f);
   Check((string)dryAgain.Diagnostic["gripContext"]=="paved/dry"&&(int)dryAgain.Diagnostic["gripContextsRetained"]>=2,"surface/weather memory retained");
   string identity=(string)dryAgain.Diagnostic["setupIdentity"];car.PowerFactor=1.15f;session.Profile.garage.Active.engine=1;var upgraded=driver.Step(session,route,sample*step,.11f);
   Check((string)upgraded.Diagnostic["setupIdentity"]!=identity&&(bool)upgraded.Diagnostic["trackMemoryRetained"],"upgrades adapt capabilities without restart");
   Check(driver.ExportLineProof()["corners"].ToString()==shape,"upgrades/weather preserve learned track parameters");
   string context=(string)upgraded.Diagnostic["gripContext"];for(int j=0;j<4;j++)car.WheelGrounded[j]=false;car.Grip=.043f;car.SurfaceIce=1;
   var air=driver.Step(session,route,sample*step,.02f);Check((string)air.Diagnostic["gripContext"]==context&&(int)air.Diagnostic["airGripSamplesExcluded"]>0,"air cannot teach fictitious tyre grip");
   for(int j=0;j<4;j++)car.WheelGrounded[j]=true;var ice=driver.Step(session,route,sample*step,.02f);Check((float)ice.Diagnostic["learnedGrip"]<=.04301f,"compound ice grip is not raised to artificial minimum");
   Check(!File.Exists(PlayerProfile.StorageOverride),"no career loaded or written");
   File.WriteAllText("/private/tmp/earth33-BH-adaptive-verification.json",new JObject{["checks"]=checks,["cases"]=evidence,["peakLineCurvature"]=maxCurve,["entries"]=entries,["plan"]=proof,["scope"]="Inactive numerical real-API fixtures. No driving, contact/landing, wet/upgraded native-lap or surveyed-circuit acceptance."}.ToString());
   Debug.Log("STIG ADAPTIVE NUMERICAL PASS "+checks);
  }finally{if(root)UnityEngine.Object.DestroyImmediate(root);PlayerProfile.StorageOverride=old;}
 }
}}
