// PREPARED SOURCE ONLY. Root must execute under actual Unity Mono after the
// current native set finishes. No child execution or acceptance has occurred.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.Core;
using EarthUnscripted.Exploration;
using B=EarthUnscripted.ESBaseline;
namespace EarthUnscripted.Editor
{
 public static class ESConditionObservationContracts
 {
  const string Stage="/private/tmp/earth33-ES-condition-observation/";
  const string RoutePathFile="/private/tmp/earth33-EI-main-gp-width/spielberg-gp-main-12m.json";
  const string RouteSha="a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71";
  static int checks;
  static void Need(bool value,string label){checks++;if(!value)throw new InvalidOperationException("ES contract: "+label);}
  static string Sha(byte[] bytes){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
  static string Option(string name){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,name);return i>=0&&i+1<a.Length?a[i+1]:null;}
  static void Same(object a,object b,string path)
  {
   if(a==null||b==null){Need(a==null&&b==null,path+" null");return;}
   var t=a.GetType();
   if(a is double d){Need(b is double q&&BitConverter.DoubleToInt64Bits(d)==BitConverter.DoubleToInt64Bits(q),path+" Double bit-exact");return;}
   if(a is float f){Need(b is float q&&BitConverter.ToInt32(BitConverter.GetBytes(f),0)==BitConverter.ToInt32(BitConverter.GetBytes(q),0),path+" Single bit-exact");return;}
   if(t.IsEnum){Need(Convert.ToInt64(a)==Convert.ToInt64(b),path+" enum");return;}
   if(t.IsPrimitive||a is string){Need(a.Equals(b),path+" value");return;}
   if(a is Array x){var y=b as Array;Need(y!=null&&x.Length==y.Length,path+" array");for(int i=0;i<x.Length;i++)Same(x.GetValue(i),y.GetValue(i),path+"["+i+"]");return;}
   var fields=t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);var other=b.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
   Need(fields.Length==other.Length,path+" field closure");
   foreach(var field in fields){var target=other.SingleOrDefault(v=>v.Name==field.Name);Need(target!=null,path+" field "+field.Name);Same(field.GetValue(a),target.GetValue(b),path+"."+field.Name);}
  }
  static JObject PhysicalStepBitExact()
  {
   int steps=0;
   for(int cohort=0;cohort<16;cohort++)
   {
    bool abs=cohort%2==0,reverse=cohort%8==6,neutral=cohort%8==7;int e=cohort%3==0?3:0,g=cohort%4==0?0:3,tyre=cohort%3,diff=cohort%4;
    var c=new PhysicalPowertrainConfig(0,.36,cohort%3==0?1.075:1,e,g,tyre,diff,cohort%4==1?.5:0,1,.45,1350,abs,.65);
    var old=new B.PhysicalPowertrainConfig(0,.36,cohort%3==0?1.075:1,e,g,tyre,diff,cohort%4==1?.5:0,1,.45,1350,abs,.65);
    var state=PhysicalVehicleState.Create(false,tyre);var previous=B.PhysicalVehicleState.Create(false,tyre);
    if(cohort%8==5){state.tyres[0].punctured=previous.tyres[0].punctured=true;state.tyres[0].gasFraction=previous.tyres[0].gasFraction=.8f;}
    var motion=new PhysicalWheelMotion();var prior=new B.PhysicalWheelMotion();motion.Gear=prior.Gear=reverse?-1:neutral?0:1;motion.PendingGear=prior.PendingGear=motion.Gear;
    var contacts=new PhysicalWheelContact[4];var before=new B.PhysicalWheelContact[4];var output=new PhysicalWheelStep();var retained=new B.PhysicalWheelStep();
    for(int w=0;w<4;w++)motion.Omega[w]=prior.Omega[w]=(reverse?-20:20)/.36;
    for(int tick=0;tick<160;tick++)
    {
     double speed=(reverse?-1:1)*(20+.01*tick),wet=cohort%4==2?.8:0,dt=cohort%4==0?.02:.01;
     for(int w=0;w<4;w++)
     {
      bool grounded=!(cohort%8==3&&w==2&&tick%7==0);double load=cohort%8==4&&w==2?0:3310.875*(1+.15*Math.Sin(tick*.1+w));
      contacts[w]=new PhysicalWheelContact{Grounded=grounded,Paved=true,HasWeather=true,Wet=wet,NormalLoad=load,ExternalGrip=1,Radius=.36,LongitudinalSpeed=speed,LateralSpeed=(w<2?1:-1)*.05,BodyCornerMass=337.5};
      before[w]=new B.PhysicalWheelContact{Grounded=grounded,Paved=true,HasWeather=true,Wet=wet,NormalLoad=load,ExternalGrip=1,Radius=.36,LongitudinalSpeed=speed,LateralSpeed=(w<2?1:-1)*.05,BodyCornerMass=337.5};
     }
     double power=tick<35?(reverse?-.7:.7):0,brake=tick>=35&&tick<125?.8:0;int? gear=reverse?-1:neutral?0:(int?)null;
     PhysicalCoupledWheelModel.Step(c,motion,state,contacts,output,dt,power,brake,0,1.51,.65,wet,0,0,0,12,0,-1,!reverse&&!neutral,gear);
     B.PhysicalCoupledWheelModel.Step(old,prior,previous,before,retained,dt,power,brake,0,1.51,.65,wet,0,0,0,12,0,-1,!reverse&&!neutral,gear);
     Same(prior,motion,"motion");Same(previous,state,"tyres");Same(retained,output,"step");steps++;
     for(int w=0;w<4;w++)if(!contacts[w].Grounded||contacts[w].NormalLoad==0)Need(output.Mu[w]==0&&output.MeanContactCapacityN[w]==0,"unloaded/air wheel actual friction capacity remains zero");
    }
   }
   return new JObject{["steps"]=steps,["sameAllMutableFieldsAndInternalContactSpeeds"]=true,["scope"]="Pure exact old/new solver comparison across declared dry/wet, ABS on/off, coasting/braking, neutral/reverse, transient loaded/unloaded and punctured cases. No Rigidbody/driving/manufacturer acceptance."};
  }
  static ReferenceConditionGripEstimate Estimate(PhysicalTyreState tyre,double load=3310.875,double mu=1.1,bool grounded=true,bool normal=true,string material="Mapped road",double wet=0,bool racing=false)
  {return AdaptiveConditionGrip.Estimate(tyre,racing,3310.875,new PhysicalWheelContact{Grounded=grounded,Paved=true,NormalLoad=load,ExternalGrip=1},mu,normal,ReferenceConditionMaterial.FromSurfaceName(material),wet,0,0,0,3,0);}
  static JObject ReferenceEstimates()
  {
   var tyre=new PhysicalTyreState();var saved=tyre.Clone();var loaded=Estimate(tyre);var unloaded=Estimate(tyre,0,0);
   Need(loaded.EstimateKnown&&loaded.ComparisonEligible&&loaded.ActualForceAvailable,"known loaded reference model estimate");
   Need(unloaded.EstimateKnown&&unloaded.ComparisonEligible&&!unloaded.ActualForceAvailable&&unloaded.ActualNormalLoadN==0&&unloaded.ActualMu==0,"grounded unloaded wheel retains model estimate, never actual force");
   Need(BitConverter.DoubleToInt64Bits(loaded.EstimatedPeakMu)==BitConverter.DoubleToInt64Bits(unloaded.EstimatedPeakMu),"reference quantity independent of current zero load");
   Need(PhysicalTyreModel.Friction(tyre,0,3310.875,true,0,0,0,0,3,1.05)==0,"actual zero-load model friction remains zero");
   Need(AdaptiveConditionGrip.ActualSupportQualified(loaded,loaded,loaded,unloaded,out int n,out double sum)&&n==3&&sum>0,"three actual loaded wheels plus one geometric unloaded wheel may compare model condition");
   Need(!AdaptiveConditionGrip.ActualSupportQualified(unloaded,unloaded,unloaded,unloaded,out _,out double zero)&&zero==0,"all-unloaded actor cannot become pace eligible through reference estimates");
   Need(!AdaptiveConditionGrip.ActualSupportQualified(loaded,loaded,unloaded,unloaded,out _,out _),"fewer than three actual force-available wheels refused");
   Need(!Estimate(tyre,grounded:false).EstimateKnown&&!Estimate(tyre,normal:false).EstimateKnown,"airborne/invalid normal remain unknown");
   Need(!Estimate(tyre,material:"Unrecognised QA pad").EstimateKnown&&!ReferenceConditionMaterial.FromSurfaceName("Unrecognised QA pad").Known,"fallback/undeclared QA material is not a measurement");
   Need(!Estimate(tyre,wet:double.NaN).EstimateKnown&&!Estimate(tyre,load:double.NaN).EstimateKnown,"invalid weather/load refused");
   var bad=tyre.Clone();bad.temperatureC=float.NaN;Need(!Estimate(bad).EstimateKnown,"invalid actual tyre state refused");
   var failed=tyre.Clone();failed.punctured=true;var knownFailure=Estimate(failed);Need(knownFailure.EstimateKnown&&!knownFailure.ComparisonEligible,"failure model estimate visible but not clean-pace qualified");
   failed=tyre.Clone();failed.gasFraction=0;Need(!Estimate(failed).ComparisonEligible,"total pressure loss not pace qualified");
   var rain=Estimate(tyre,wet:.8);Need(rain.EstimateKnown&&rain.EstimatedPeakMu<loaded.EstimatedPeakMu,"declared weather enters same reference tyre model");
   Same(saved,tyre,"reference estimate read-only tyre state");
   return new JObject{["loaded"]=JObject.FromObject(loaded),["unloaded"]=JObject.FromObject(unloaded),["scope"]="Known means declared model-state estimate, not measured road friction, current traction or surveyed support."};
  }
  static ControlledBrakingObservation HealthyOnset()
  {
   var w=new ControlledBrakingWheelEvidence{Grounded=true,SignedSlip=-.103,Omega=(1-.103)*20/.36,Radius=.36,ContactSpeed=20,LateralContactSpeed=0,BrakePressure=.4,ServiceBrakeTorque=1000,NormalLoad=3310.875,Mu=1.1,InflationRatio=1};
   return new ControlledBrakingObservation{PhysicalModel=true,WheelKinematicsKnown=true,FactoryAbs=true,Asphalt=true,ContactsUsable=true,GripKnown=true,ConsumedBrake=.408,ConsumedPower=0,SignedBodySpeed=20,AbsControl=new PhysicalPowertrainConfig(0,.36,1,0,0,0,0,0).AbsControl,Wheel0=w,Wheel1=w,Wheel2=w,Wheel3=w};
  }
  static JObject BrakingEvidence()
  {
   var good=HealthyOnset();Need(good.AbsControl.Known&&good.AbsControl.Enabled&&.103<good.AbsControl.TargetSlip,"normal regime read from actual configured descriptor");Need(AdaptiveControlledBrakingEvidence.IsHealthy(good),"normal-onset row inside configured target may qualify without intervention flag");
   var old=good;old.AbsControl=default(PhysicalAbsControlDescriptor);Need(!AdaptiveControlledBrakingEvidence.IsHealthy(old),"missing descriptor retains original .10 conservative gate");
   for(int kind=0;kind<15;kind++)
   {
    var o=good;var w=o.Wheel0;
    switch(kind){case 0:o.FactoryAbs=false;break;case 1:o.AbsControl=new PhysicalAbsControlDescriptor(false);break;case 2:w.SignedSlip=-.111;w.Omega=(1+w.SignedSlip)*20/.36;break;case 3:w.SignedSlip=.021;w.Omega=(1+w.SignedSlip)*20/.36;break;case 4:w.Punctured=true;break;case 5:w.NormalLoad=0;break;case 6:w.Mu=0;break;case 7:w.Omega+=1;break;case 8:o.Handbrake=.002;break;case 9:o.ConsumedPower=.03;break;case 10:o.GripKnown=false;break;case 11:o.ContactsUsable=false;break;case 12:o.Collision=true;break;case 13:o.WheelKinematicsKnown=false;break;case 14:o.BodySideslip=.061;break;}
    o.Wheel0=w;Need(!AdaptiveControlledBrakingEvidence.IsHealthy(o),"existing negative braking guard "+kind);
   }
   var regulated=good;var r=regulated.Wheel0;r.SignedSlip=-.15;r.Omega=(1+r.SignedSlip)*20/.36;r.AbsIntervening=true;regulated.Wheel0=r;Need(AdaptiveControlledBrakingEvidence.IsHealthy(regulated),"existing bounded actually-regulated exception retained");r.SignedSlip=-.181;r.Omega=(1+r.SignedSlip)*20/.36;regulated.Wheel0=r;Need(!AdaptiveControlledBrakingEvidence.IsHealthy(regulated),"regulated ceiling not relaxed");
   var results=new JArray();
   foreach(int lap in new[]{2,3})
   {
    var lines=File.ReadAllLines(Stage+"fixtures/onset-lap"+lap+".jsonl");Need(lines.Length==6,"retained exact closed onset neighbours");var raw=JObject.Parse(lines[2]);
    var observed=raw["observation"].ToObject<ControlledBrakingObservation>();var legacy=raw["observation"].ToObject<EarthUnscripted.ESLegacyEvidence.ControlledBrakingObservation>();
    Need(!EarthUnscripted.ESLegacyEvidence.AdaptiveControlledBrakingEvidence.IsHealthy(legacy)&&!AdaptiveControlledBrakingEvidence.IsHealthy(observed),"old/current missing-descriptor onset refuses as retained original");
    observed.AbsControl=new PhysicalPowertrainConfig(0,.36,1.075,3,3,3,3,0).AbsControl;
    Need(AdaptiveControlledBrakingEvidence.IsHealthy(observed),"exact real closed onset qualifies only with actual declared normal controller regime");
    results.Add(new JObject{["lap"]=lap,["originalObservationFixedSeconds"]=raw["observationFixedSeconds"],["descriptorRecipe"]=observed.AbsControl.ControllerRecipe,["targetSlip"]=observed.AbsControl.TargetSlip,["scope"]="Read-only what-if classification of exact retained data; no replay/driven learning acceptance."});
   }
   return new JObject{["closedOnsetWhatIf"]=results,["scope"]="All existing actuator/contact/kinematic/no-hazard and .18 regulated ceiling retained; no physics/ABS target retune."};
  }
  static void Set(object target,string property,object value)=>target.GetType().GetProperty(property,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(target,value);
  static JObject PhysicalChannels(GameSession s)
  {
   var b=s.Car.Body;return new JObject{["profile"]=JsonUtility.ToJson(s.Profile),["position"]=new JArray(b.position.x,b.position.y,b.position.z),["rotation"]=new JArray(b.rotation.x,b.rotation.y,b.rotation.z,b.rotation.w),["velocity"]=new JArray(b.linearVelocity.x,b.linearVelocity.y,b.linearVelocity.z),["angularVelocity"]=new JArray(b.angularVelocity.x,b.angularVelocity.y,b.angularVelocity.z),["mass"]=b.mass,["linearDamping"]=b.linearDamping,["angularDamping"]=b.angularDamping,["physicalSetup"]=s.Car.PhysicalSetupIdentity,["input"]=new JArray(s.Input.Steer,s.Input.Throttle,s.Input.Brake,s.Input.Handbrake),["damage"]=s.Car.Damage,["timeScale"]=Time.timeScale,["fixedDelta"]=Time.fixedDeltaTime};
  }
  static JObject StrictCurrentCheckpoint(string path,string expected)
  {
   byte[] bytes=File.ReadAllBytes(path);Need(Sha(bytes)==expected,"root-frozen current checkpoint file pin");var original=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
   byte[] routeBytes=File.ReadAllBytes(RoutePathFile);Need(Sha(routeBytes)==RouteSha,"exact current EI route source");var root=new GameObject("ES nonplaying strict current knowledge fixture");root.SetActive(false);
   try
   {
    var s=root.AddComponent<GameSession>();var actor=new GameObject("ES actual inactive Brook APIs");actor.transform.SetParent(root.transform,false);actor.AddComponent<Rigidbody>();var car=actor.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(car,null);var visual=actor.AddComponent<CarVisual>();visual.Build(Color.red,true,0);car.Visual=visual;
    var profile=new PlayerProfile();int credits=8520;var garage=profile.garage;for(int p=0;p<6;p++)for(int level=0;level<3;level++){var tx=GarageRules.Upgrade(garage,credits,p);Need(tx!=null,"disposable full hardware fixture");garage=tx.Garage;credits=tx.Credits;}profile.garage=garage;profile.credits=credits;
    var input=actor.AddComponent<DriverInput>();input.enabled=false;input.Profile=profile;car.Input=input;Set(s,"Car",car);Set(s,"Profile",profile);Set(s,"Input",input);car.ApplyTuning(garage.Active);
    var world=root.AddComponent<WorldBuilder>();var decode=typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic);world.PrepareRegionGeometry((GeoRegion)decode.Invoke(null,new object[]{System.Text.Encoding.UTF8.GetString(routeBytes)}));Set(s,"World",world);
    Need((string)original["routeFingerprint"]==RacingDriverV2.Fingerprint(world.Route),"current checkpoint really belongs to current geometry");var unchanged=PhysicalChannels(s);var driver=new RacingDriverV2(.9,.9);driver.RestoreCheckpoint(s,world.Route,original);var after=driver.ExportCheckpoint();Need(JToken.DeepEquals(unchanged,PhysicalChannels(s)),"current strict restore changes no body/input/profile/setup/time channels");
    foreach(string field in new[]{"profile","completedLearningLaps","gripMemory","yawResponseGain","brakeGain","speedUseMultiplier","traceBriefState"})Need(JToken.DeepEquals(original[field],after[field]),"current general knowledge preserved "+field);
    var a=(JObject)original["cornerLearningV1"];var b=(JObject)after["cornerLearningV1"];
    Need((bool)b["calibrationQualified"]==false&&(string)a["activeContext"]!=(string)b["activeContext"],"new observation recipe creates cautious fresh context");Need(JToken.DeepEquals(a["entries"],b["entries"]),"all current saved entry JSON retained exactly");
    var oldRecords=(JArray)a["learner"]["records"];var records=(JArray)b["learner"]["records"];Need(records.Count>=oldRecords.Count,"current history retained");for(int i=0;i<oldRecords.Count;i++)Need(JToken.DeepEquals(oldRecords[i],records[i]),"current history prefix "+i);
    foreach(JObject state in (JArray)a["learner"]["states"]){var n=((JArray)b["learner"]["states"]).OfType<JObject>().Single(x=>(string)x["context"]==(string)state["context"]&&(string)x["corner"]==(string)state["corner"]);Need(JToken.DeepEquals(state["stable"],n["stable"])&&JToken.DeepEquals(state["ordinal"],n["ordinal"]),"current policies/ordinals retained");if(a["learner"]["pending"]?.Type==JTokenType.Null)Need(JToken.DeepEquals(state,n),"entire current saved state retained with no pending cancellation");}
    var type=typeof(RacingDriverV2).GetNestedType("AdaptiveCornerSession",BindingFlags.NonPublic);var ctor=type.GetConstructor(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(string),typeof(JObject)},null);string savedProfile=(string)a["learner"]["profile"];
    void Refuse(JObject extension,string label){bool refused=false;try{ctor.Invoke(new object[]{savedProfile,extension});}catch(TargetInvocationException e){refused=e.InnerException is ArgumentException;}Need(refused,label);}
    var future=(JObject)a.DeepClone();future["conditionGripRecipe"]="future-unrecognised-condition-v99";Refuse(future,"unknown future top recipe refused without parent re-sign");
    var unknownEntry=(JObject)a.DeepClone();var entry=((JObject)unknownEntry["entries"]).Properties().FirstOrDefault(x=>(bool?)x.Value["ConditionGripKnown"]==true);Need(entry!=null,"current history includes a known legacy entry");entry.Value["ConditionGripRecipe"]="future-unrecognised-entry-v99";Refuse(unknownEntry,"unknown future entry recipe refused");
    Need(Sha(File.ReadAllBytes(path))==expected,"root frozen current original bytes unchanged");
    return new JObject{["completedLearningLaps"]=after["completedLearningLaps"],["retainedRecordPrefix"]=oldRecords.Count,["newContextCalibrationQualified"]=false,["scope"]="Actual Unity Mono strict original parent/nested restore on a root-FROZEN current checkpoint; legacy recipes recognised only for restoration, old entries/policies not current-comparable."};
   }
   finally{UnityEngine.Object.DestroyImmediate(root);}
  }
  public static JObject RunContracts(string current,string currentSha)
  {
   checks=0;Need(!Application.isPlaying,"inactive actual Unity only");Need(UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"no live or inactive owner session");Need(!string.IsNullOrWhiteSpace(current)&&Path.IsPathRooted(current)&&File.Exists(current)&&Path.GetFileName(current)!="learner-checkpoint-latest.json"&&currentSha!=null&&currentSha.Length==64,"root must freeze current checkpoint after live set, not read active latest");
   var originalFixtures=JObject.Parse(File.ReadAllText(Stage+"fixtures/PINS.json"));foreach(var pin in ((JObject)originalFixtures["files"]).Properties())Need(Sha(File.ReadAllBytes(Stage+"fixtures/"+pin.Name))==(string)pin.Value,"frozen source/closed fixture "+pin.Name);
   var physics=PhysicalStepBitExact();var reference=ReferenceEstimates();var braking=BrakingEvidence();var historic=EBHistoricalRouteKnowledgeContracts.RunContracts();var currentResult=StrictCurrentCheckpoint(current,currentSha);
   Need(AdaptiveConditionGrip.KnownRecipe(AdaptiveConditionGrip.LegacyVersion)&&!AdaptiveConditionGrip.KnownRecipe("future-v99"),"explicit legacy allowlist, no future version waiver");
   return new JObject{["status"]="passed",["checks"]=checks,["physicalStepBitExact"]=physics,["referenceEstimate"]=reference,["brakingEvidence"]=braking,["strictHistoricalKnowledge"]=historic,["strictRootFrozenCurrentKnowledge"]=currentResult,["nativeAccepted"]=false,["scope"]="Prepared inactive API/solver/strict original restoration contracts. A pass still requires root native current-input/replay/telemetry and acceptance; no survey/manufacturer or physical force calibration claim."};
  }
  public static void Run()
  {
   string output=Option("-earthUnscriptedConditionObservationReceipt");if(output==null||!Path.IsPathRooted(output)||File.Exists(output))throw new InvalidDataException("Fresh absolute ES receipt required");JObject r;int code=1;
   try{r=RunContracts(Option("-earthUnscriptedFrozenCurrentKnowledge"),Option("-earthUnscriptedFrozenCurrentKnowledgeSha256"));code=0;}catch(Exception e){Debug.LogException(e);r=new JObject{["status"]="failed",["checks"]=checks,["error"]=e.ToString(),["nativeAccepted"]=false};}
   r["unityVersion"]=Application.unityVersion;r["endedUtc"]=DateTime.UtcNow.ToString("o");File.WriteAllText(output,r.ToString());EditorApplication.Exit(code);
  }
 }
}
