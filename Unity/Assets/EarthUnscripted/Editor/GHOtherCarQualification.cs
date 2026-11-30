// Source prepared for coordinator-owned actual Unity/Mono execution. No native acceptance follows.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEditor;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class GHOtherCarQualification
 {
  const BindingFlags AnyInstance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
  const string Seed="/private/tmp/earth33-CA-coordinator/FZ-final-two-native-checkpoint.json",SeedSha="3334f99ce4e5e64fe3e2f1ed2a9ab4e7b0ca2ef2d8e53a1196461113936fadc0";
  const string RouteSource="/private/tmp/earth33-EI-main-gp-width/spielberg-gp-main-12m.json",RouteSha="a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71";
  static int checks;static JArray attempted;static double activeFrontBrakeBias;
  static void Need(bool ok,string why){checks++;if(!ok)throw new InvalidOperationException("GH other cars: "+why);}
  static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
  static string Sha(string path){using(var h=SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  static void Set(object target,string property,object value)=>target.GetType().GetProperty(property,AnyInstance).SetValue(target,value);
  static object Field(object target,string field)=>target.GetType().GetField(field,AnyInstance).GetValue(target);
  static object Call(object target,string method,params object[] args)=>target.GetType().GetMethod(method,AnyInstance).Invoke(target,args);
  static string Opt(string flag){var a=Environment.GetCommandLineArgs();int at=Array.IndexOf(a,flag);return at>=0&&at+1<a.Length?a[at+1]:null;}
  sealed class Car {public int Model;public string Id,Archive;}
  static Car[] Admit(string root)
  {
   Need(!ImportedVehicleCatalogue.Entries.Any(),"fresh actual imported catalogue required");
   VehiclePackLibrary.Initialize(root,Path.Combine(Application.streamingAssetsPath,"VehiclePacks"));
   var cars=Enumerable.Range(0,4).Select(i=>new Car{Model=i,Id=new[]{"builtin.brook-coupe","builtin.meridian-gt","builtin.summit-rs","builtin.apex-single-seat"}[i]}).ToList();
   string[] ids={"earthunscripted.vw-splittie","earthunscripted.hekla-formula-offroad"};
   string[] hashes={"4aba3feceabec55e190eaca9e371af689a0320bdf04053443d5fc79baf2f23ca","286132f90cdd3449f4fefc8724f65359fd313364d6663750f8bdf0e6499e5999"};
   for(int i=0;i<2;i++){var item=ImportedVehicleCatalogue.Find(ids[i]);Need(item!=null,"exact current imported ID");var pack=VehiclePackLibrary.ForModel(item.Model);Need(pack!=null&&pack.ArchiveHash==hashes[i]&&pack.Settings.Version=="2.0.0"&&pack.Settings.Revision==4,"actual admitted archive/version/revision, no legacy substitute");cars.Add(new Car{Model=item.Model,Id=ids[i],Archive=pack.ArchiveHash});}
   return cars.ToArray();
  }
  static PhysicalVehicleState Tyres(Car car,int level)
  {var t=PhysicalVehicleState.Create(car.Model==3,level);if(car.Id=="earthunscripted.hekla-formula-offroad")foreach(var w in t.tyres)w.tread=PhysicalTread.AllTerrain;return t;}
  static OwnedCar Owned(Car car,int level)
  {var o=new OwnedCar{id=Guid.NewGuid().ToString("N"),model=car.Model,packVehicleId=car.Model>=4?car.Id:null};for(int i=0;i<6;i++)o.SetLevel(i,level);o.physicalState=Tyres(car,level);return o;}
  static PhysicalWheelContact[] Contacts(PhysicalPowertrainConfig c,double mass,double speed,double lateral=0,double wet=0)
  {return Enumerable.Range(0,4).Select(i=>new PhysicalWheelContact{Grounded=true,Paved=true,HasWeather=true,Wet=wet,Radius=c.Radius,NormalLoad=mass*9.81/4,LongitudinalSpeed=speed,LateralSpeed=lateral,BodyCornerMass=mass/4,ExternalGrip=1}).ToArray();}
  static PhysicalWheelMotion Motion(PhysicalPowertrainConfig c,int gear,double speed,double? rpm=null)
  {var s=new PhysicalWheelMotion{Gear=gear,PendingGear=gear,EngineOmega=(rpm??Math.Max(c.IdleRpm,Math.Abs(speed*c.Ratio(gear)/c.Radius)*30/Math.PI))*Math.PI/30};for(int i=0;i<4;i++)s.Omega[i]=speed/c.Radius;return s;}
  static double[] Work(PhysicalWheelStep r,string key)=>(double[])Field(r,key);
  static double Energy(PhysicalPowertrainConfig c,PhysicalWheelMotion s,PhysicalWheelContact[] p,double[] vx=null,double[] vy=null)
  {double value=.5*c.EngineInertia*s.EngineOmega*s.EngineOmega;for(int i=0;i<4;i++)value+=.5*c.WheelInertia*s.Omega[i]*s.Omega[i]+.5*p[i].BodyCornerMass*(Math.Pow(vx==null?p[i].LongitudinalSpeed:vx[i],2)+Math.Pow(vy==null?p[i].LateralSpeed:vy[i],2));return value;}
  static void Step(PhysicalPowertrainConfig c,PhysicalWheelMotion s,PhysicalVehicleState t,PhysicalWheelContact[] p,PhysicalWheelStep r,double dt,double power=0,double brake=0,bool automatic=true,int? requested=null,double clutch=1,bool requestedAssist=false,bool launchAssist=true,bool start=false)
  {
   double before=Energy(c,s,p);var beforeMotion=JObject.FromObject(s);
   try{PhysicalCoupledWheelModel.Step(c,s,t,p,r,dt,power,brake,0,1+.17*c.TyreLevel,activeFrontBrakeBias,0,0,0,0,20,0,-1,automatic,requested,clutch,requestedAssist,launchAssist,start);}
   catch(Exception error){string failure=Path.Combine(Path.GetTempPath(),"EarthUnscriptedGH6-solver-failure-"+Guid.NewGuid().ToString("N")+".json");File.WriteAllText(failure,new JObject{["config"]=JObject.FromObject(c),["motionBeforeStep"]=beforeMotion,["motionAfterFailure"]=JObject.FromObject(s),["lastInternalCoupling"]=JObject.FromObject(r.ClutchEvidence),["completedOrPartialStep"]=JObject.FromObject(r),["contacts"]=JArray.FromObject(p),["arguments"]=new JObject{["dt"]=dt,["power"]=power,["brake"]=brake,["automatic"]=automatic,["requestedGear"]=requested.HasValue?new JValue(requested.Value):JValue.CreateNull(),["clutch"]=clutch,["requestedAssist"]=requestedAssist,["launchAssist"]=launchAssist,["start"]=start},["case"]=attempted.Last?.DeepClone(),["error"]=error.ToString()}.ToString());Debug.Log("GH6 SOLVER FAILURE "+failure);throw;}
   double after=Energy(c,s,p,Work(r,"WorkLong"),Work(r,"WorkLat"));double loss=r.EngineDragLossJ+r.ClutchHeatJ+r.TransmissionLossJ+r.DifferentialLossJ+r.BrakeHeatJ+r.RollingHeatJ+r.SlipHeatJ.Sum();
   Need(Finite(after)&&Finite(loss)&&Math.Abs(after-before-r.CombustionWorkJ-r.StarterWorkJ+loss)<=1e-8*Math.Max(1,Math.Max(before,after)),"per-step work identity");
   Need(r.CombustionWorkJ>=0&&r.StarterWorkJ>=0&&loss>=0&&Math.Abs(r.ClutchTorqueNm)<=c.ClutchCapacityNm+1e-6,"passive hardware-bounded work/clutch");
   for(int i=0;i<4;i++){Need(Finite(s.Omega[i])&&Finite(r.SlipRatio[i]),"finite actual rotor/slip");Need(Math.Sqrt(r.LongitudinalForce[i]*r.LongitudinalForce[i]+r.LateralForce[i]*r.LateralForce[i])<=r.MeanContactCapacityN[i]*1.000002+1e-6,"one combined force budget");if(!p[i].Grounded||p[i].NormalLoad==0)Need(r.Mu[i]==0&&r.MeanContactCapacityN[i]==0,"no unloaded or airborne grip");}
   double eps=8*(Math.Ceiling(dt/.001)+1)*2.2204460492503131e-16;Need(r.AutomaticBlipThrottle>=0&&r.AutomaticBlipThrottle<=1+eps&&r.CombustionThrottleCommand>=0&&r.CombustionThrottleCommand<=1+eps,"weighted command bound with finite accumulation error only");
  }
  static void Same(object a,object b,string path)
  {
   if(a==null||b==null){Need(a==null&&b==null,path+" null");return;}
   var type=a.GetType();if(a is double d){Need(b is double q&&BitConverter.DoubleToInt64Bits(d)==BitConverter.DoubleToInt64Bits(q),path+" double bits");return;}
   if(a is float f){Need(b is float q&&BitConverter.ToInt32(BitConverter.GetBytes(f),0)==BitConverter.ToInt32(BitConverter.GetBytes(q),0),path+" float bits");return;}
   if(type.IsEnum){Need(Convert.ToInt64(a)==Convert.ToInt64(b),path+" enum");return;}if(type.IsPrimitive||a is string){Need(a.Equals(b),path+" scalar");return;}
   if(a is Array ar){var br=b as Array;Need(br!=null&&ar.Length==br.Length,path+" array closure");for(int i=0;i<ar.Length;i++)Same(ar.GetValue(i),br.GetValue(i),path+"["+i+"]");return;}
   var af=type.GetFields(AnyInstance).Where(x=>x.Name!="ClutchEvidence").ToArray();var bf=b.GetType().GetFields(AnyInstance).Where(x=>x.Name!="ClutchEvidence").ToArray();Need(af.Length==bf.Length,path+" full field closure");foreach(var member in af){var g=bf.SingleOrDefault(x=>x.Name==member.Name);Need(g!=null,path+" retained field");Same(member.GetValue(a),g.GetValue(b),path+"."+member.Name);}
  }
  static void InternalCoupling(PhysicalPowertrainConfig c,PhysicalWheelStep r,double dt)
  {
   var e=r.ClutchEvidence;Need(e.Enabled&&e.Count==(int)Math.Ceiling(dt/.001),"exact enabled substep count");double heat=0;
   for(int i=0;i<e.Count;i++)
   {
    double bound=e.availableCapacityNm[i]*e.h[i],slip=e.engineBefore[i]-e.shaftBefore[i],unconstrained=slip/e.inverseInertia[i];double expected=Math.Max(-bound,Math.Min(bound,unconstrained));
    Need(Finite(e.appliedImpulseNs[i])&&e.h[i]>0&&e.h[i]<=.001000001&&e.inverseInertia[i]>0&&e.availableCapacityNm[i]>=0,"finite existing coupling instant");
    Need(Math.Abs(e.appliedImpulseNs[i]-expected)<=1e-10*Math.Max(1,Math.Abs(expected)),"actual finite Coulomb impulse, no extra viscous torque");
    Need(Math.Abs(e.appliedImpulseNs[i])<=bound+1e-9&&e.availableCapacityNm[i]<=c.ClutchCapacityNm+1e-9,"instant hardware capacity");
    double j=e.appliedImpulseNs[i];Need(Math.Abs(e.engineAfter[i]-(e.engineBefore[i]-j/c.EngineInertia))<1e-8,"actual engine angular impulse");Need(Math.Abs(e.shaftAfter[i]-(e.shaftBefore[i]+j*(e.inverseInertia[i]-1/c.EngineInertia)))<1e-8,"actual driven-wheel shaft angular impulse");
    double expectedHeat=Math.Max(0,j*slip-.5*e.inverseInertia[i]*j*j);Need(e.heatJ[i]>=0&&Math.Abs(e.heatJ[i]-expectedHeat)<=1e-9*Math.Max(1,expectedHeat),"passive clutch heat from actual impulse");heat+=e.heatJ[i];
   }
   Need(Math.Abs(heat-r.ClutchHeatJ)<=1e-9*Math.Max(1,heat),"captured clutch heat equals completed step");
  }
  static JObject ObserverContracts(Car car,OwnedCar owned,PhysicalPowertrainConfig c)
  {
   int steps=0,captures=0;double mass=GarageRules.Catalogue[car.Model].Mass;
   for(int regime=0;regime<8;regime++)
   {
    var off=Motion(c,regime==3?0:regime==4?-1:Math.Min(3,c.GearCount),regime==4?-2:6);var on=off.Clone();var t=owned.physicalState.Clone();if(regime==6){t.tyres[0].punctured=true;t.tyres[0].gasFraction=.7f;}if(regime==7)foreach(var w in t.tyres){w.wear=.7f;w.temperatureC=80;}var u=t.Clone();var a=new PhysicalWheelStep();var b=new PhysicalWheelStep();Need(!a.ClutchEvidence.Enabled&&!b.ClutchEvidence.Enabled,"observer defaults disabled");b.ClutchEvidence.Enabled=true;
    for(int tick=0;tick<120;tick++)
    {
     double dt=regime==7?.1:regime==1?.02:.01,speed=regime==4?-2:6+.01*tick;var p=Contacts(c,mass,speed,.1,regime==1?.7:0);if(regime==5){p[2].Grounded=tick%7!=0;p[3].NormalLoad=0;}
     double power=tick<35?(regime==4?-.7:.7):tick>104?.2:0,brake=tick>=35&&tick<=104?.6:0;bool automatic=regime!=2&&regime!=3&&regime!=4;int? requested=regime==3?0:regime==4?-1:regime==2?Math.Min(2,c.GearCount):(int?)null;double clutch=regime==2?.4:regime==3?0:1;
     Step(c,off,t,p,a,dt,power,brake,automatic,requested,clutch,false,regime!=2);Step(c,on,u,p,b,dt,power,brake,automatic,requested,clutch,false,regime!=2);
     Same(off,on,"observer motion");Same(t,u,"observer saved tyres");Same(a,b,"observer complete outputs");Need(a.ClutchEvidence.Count==0,"disabled capture remains empty");InternalCoupling(c,b,dt);captures+=b.ClutchEvidence.Count;steps++;
    }
   }
   return new JObject{["regimes"]=8,["stepsPerVariant"]=steps,["capturedSubsteps"]=captures,["allMutableFieldsBitExactOffOn"]=true,["actualInternalCoulombAndHeat"]=true,["scope"]="Current solver observer off/on only. Automatic mechanics deliberately differ from old DY and are not compared to that historical kernel."};
  }
  static double CoastSpeed(PhysicalPowertrainConfig c,int gear)
  {double lower=c.DownshiftRpm*c.Ratio(gear)/c.Ratio(gear-1),rpm=(lower+c.DownshiftRpm)*.5;return rpm*Math.PI/30*c.Radius/c.Ratio(gear);}
  static JObject Modes(Car car,OwnedCar owned,PhysicalPowertrainConfig c)
  {
   double mass=GarageRules.Catalogue[car.Model].Mass,speed=CoastSpeed(c,3);var results=new JArray();
   foreach(double wet in new[]{0.0,.7})
   {
    var s=Motion(c,3,speed);var t=owned.physicalState.Clone();var r=new PhysicalWheelStep();int shifts=0;bool blip=false,open=false;double slip=0;
    for(int i=0;i<300;i++){Step(c,s,t,Contacts(c,mass,speed,.3,wet),r,.01);shifts+=r.ShiftStarted?1:0;blip|=r.AutomaticBlipThrottle>0;open|=r.AutomaticShiftObserved&&r.EffectiveClutchEngagement==0;for(int w=0;w<4;w++)if(c.Share(w)>0)slip=Math.Min(slip,r.SlipRatio[w]);Need(!r.AutomaticShiftFailed,"healthy car-specific automatic coast must not fail");}
    results.Add(new JObject{["mode"]="automatic coast3to2",["wet"]=wet,["speedMps"]=speed,["shifts"]=shifts,["actualGear"]=s.Gear,["worstDrivenSlip"]=slip});Need(shifts==1&&s.Gear==2&&blip&&open,"one correctly selected physical downshift, no cascade");Need(slip>-.10,"healthy matched coast cannot cross unnecessary driven braking-slip threshold: "+slip);
   }
   var semi=Motion(c,3,speed,c.IdleRpm);var st=owned.physicalState.Clone();var sr=new PhysicalWheelStep();int semiShifts=0;bool semiBlip=false,semiOpen=false;
   for(int i=0;i<300;i++){Step(c,semi,st,Contacts(c,mass,speed,.1),sr,.01,0,0,false,2,1,true,true);semiShifts+=sr.ShiftStarted?1:0;semiBlip|=sr.AutomaticBlipThrottle>0;semiOpen|=sr.AutomaticShiftObserved&&sr.EffectiveClutchEngagement==0;Need(!sr.AutomaticShiftFailed,"requested semi match must not fail");}Need(semi.Gear==2&&semiShifts==1&&semiBlip&&semiOpen,"semi obeys only requested gear with physical assist");
   foreach(double clutch in new[]{0.0,.4,1.0})
   {var s=Motion(c,1,0,c.IdleRpm);var t=owned.physicalState.Clone();var r=new PhysicalWheelStep();Step(c,s,t,Contacts(c,mass,0),r,.01,0,0,false,1,clutch,false,false);Need(Math.Abs(r.EffectiveClutchEngagement-clutch)<1e-12&&Math.Abs(r.ClutchTorqueNm)<=c.ClutchCapacityNm*clutch+1e-6,"raw manual absolute clutch command/capacity");Need(!r.AutomaticShiftObserved&&r.AutomaticBlipThrottle==0,"manual has no hidden matching");if(clutch==0)Need(r.ClutchTorqueNm==0&&r.ClutchHeatJ==0,"pressed raw pedal fully disconnects");else Need(Math.Abs(r.ClutchTorqueNm)>.001,"raw clutch really loads engine");}
   var lever=Motion(c,3,speed);var lt=owned.physicalState.Clone();var lr=new PhysicalWheelStep();Step(c,lever,lt,Contacts(c,mass,speed),lr,.01,0,0,false,2,1,false,false);Need(lever.Gear==3&&lr.ManualGearRequestRefused,"engaged clutch refuses raw lever");Step(c,lever,lt,Contacts(c,mass,speed),lr,.01,0,0,false,2,.4,false,false);Need(lever.Gear==3&&lr.ManualGearRequestRefused,"partial clutch refuses raw lever");Step(c,lever,lt,Contacts(c,mass,speed),lr,.01,0,0,false,2,0,false,false);Need(lever.Gear==2&&lr.ClutchTorqueNm==0&&lever.ShiftRemaining==0,"open raw clutch admits actual ratio immediately");Step(c,lever,lt,Contacts(c,mass,speed),lr,.01,0,0,false,0,1,false,false);Need(lever.Gear==0&&lr.ClutchTorqueNm==0,"manual neutral mechanically disconnected");
   var rev=Motion(c,-1,-2,c.IdleRpm);Step(c,rev,owned.physicalState.Clone(),Contacts(c,mass,-2),lr,.01,-.2,0,false,-1,.5,false,false);Need(rev.Gear==-1&&!lr.AutomaticShiftObserved,"manual reverse direction retained");
   var stopped=Motion(c,c.GearCount,0,c.IdleRpm);var stoppedTyres=owned.physicalState.Clone();double launchAt=-1;for(int i=0;i<400;i++){Step(c,stopped,stoppedTyres,Contacts(c,mass,0),lr,.01,1);if(launchAt<0&&stopped.Gear==1)launchAt=(i+1)*.01;Need(!lr.AutomaticShiftFailed,"highest-gear stopped launch has no controller failure");}Need(launchAt>0&&launchAt<=4,"highest available gear reaches launch gear within finite4s");
   var up=Motion(c,1,(c.UpshiftRpm+200)*Math.PI/30*c.Radius/c.Ratio(1),c.UpshiftRpm+200);var upTyres=owned.physicalState.Clone();bool upRequested=false;double upSpeed=(c.UpshiftRpm+200)*Math.PI/30*c.Radius/c.Ratio(1);for(int i=0;i<200;i++){Step(c,up,upTyres,Contacts(c,mass,upSpeed),lr,.01,.7);upRequested|=lr.ShiftStarted;Need(!lr.AutomaticShiftFailed,"ordinary car-specific upshift no failure");}Need(upRequested&&up.Gear>=2,"own RPM upshift available");
   var limit=Motion(c,c.GearCount,0,c.LimiterRpm+250);Step(c,limit,owned.physicalState.Clone(),Contacts(c,mass,0),lr,.01,1,0,false,c.GearCount,0,false,false);Need(limit.Gear==c.GearCount&&lr.Limiter&&lr.CombustionWorkJ==0,"highest ratio and own RPM limiter apply to actual engine");
   lr.ClutchEvidence.Enabled=true;var stall=Motion(c,1,0,c.IdleRpm);var stallTyres=owned.physicalState.Clone();double stallAt=-1;for(int i=0;i<500;i++){Step(c,stall,stallTyres,Contacts(c,mass,0),lr,.01,0,0,false,1,1,false,false);if(!stall.EngineRunning&&stallAt<0)stallAt=(i+1)*.01;}Need(stallAt>0&&!stall.EngineRunning,"raw clutch dump stalls actual engine");
   for(int i=0;i<100;i++){Step(c,stall,stallTyres,Contacts(c,mass,0),lr,.01,0,0,false,1,0,false,false);Need(!stall.EngineRunning&&lr.CombustionWorkJ==0&&lr.StarterWorkJ==0,"clutch alone never restarts engine");}
   Step(c,stall,stallTyres,Contacts(c,mass,0),lr,.01,0,0,false,1,1,false,false,true);Need(lr.StarterWorkJ==0,"starter interlock respects actual raw pedal");double starterWork=0;for(int i=0;i<300;i++){Step(c,stall,stallTyres,Contacts(c,mass,0),lr,.01,0,0,false,1,0,false,false,true);starterWork+=lr.StarterWorkJ;}Need(stall.EngineRunning&&starterWork>0,"finite starter work restarts own engine inertia");
   return new JObject{["automaticCoasts"]=results,["semiRequestedShiftCount"]=semiShifts,["manualClutchLeverNeutralReverse"]=true,["firstStoppedLaunchGearSeconds"]=launchAt,["stallSeconds"]=stallAt,["starterMechanicalWorkJ"]=starterWork,["ownLimiterAndHighestGear"]=true};
  }
  static GarageState Fixture(Car car,int level,out JObject ledger)
  {
   var original=GarageRules.CreateDefault();original.Active.physicalState=PhysicalVehicleState.Create(false,0);GarageState result;
   if(level==3){GarageTransaction tx=car.Model==0?RuntimeQaSilverstoneComparison.BuildFullyUpgradedFixture(original,1200,out ledger):RuntimeQaSilverstoneComparison.BuildOtherCarFixture(original,1200,car.Model,out ledger);result=tx.Garage;Need(tx.Credits==1200,"explicit QA funding nets1200");if(car.Model!=0)Need((bool)ledger["originalBrookRetained"]&&((JArray)ledger["transactions"]).Count==19,"real purchase plus18 upgrades retains Brook");}
   else{ledger=new JObject{["baseFactoryFixture"]=true,["uiPurchaseVerified"]=false};if(car.Model==0)result=original.Clone();else{var tx=GarageRules.Buy(original,1200+GarageRules.Catalogue[car.Model].Price,car.Model,false);Need(tx!=null&&tx.Credits==1200&&tx.Garage.cars.Count==2,"base real nontrade purchase and exact funding");result=tx.Garage;}}
   if(result.Active.physicalState==null)result.Active.physicalState=Tyres(car,level);Need(result.Active.model==car.Model&&Enumerable.Range(0,6).All(i=>result.Active.Level(i)==level),"exact active hardware levels");return result;
  }
  static JObject PrivateSaveAndRepairs(GarageState garage,string path)
  {
   string previous=PlayerProfile.StorageOverride;try
   {
    PlayerProfile.StorageOverride=path;var profile=new PlayerProfile{garage=garage.Clone(),credits=1200,transmissionMode=2,clutchPath="/GHPrivatePedals/clutch",clutchRest=1,clutchFull=-1,hPatternEnabled=true,shiftUpPath="/GHPrivateWheel/up",shiftDownPath="/GHPrivateWheel/down",engineStartPath="/GHPrivateWheel/start"};profile.hPatternGearPaths[2]="/GHPrivateShifter/one";profile.careerName="GH disposable fixture";profile.rewardedEvents.Add("GH-preserved-reward");
    var ghSaveInput=JObject.FromObject(profile.garage);
    Need(profile.Save(),"private profile save");var loaded=PlayerProfile.Load();Need(!loaded.LoadBlocked&&loaded.credits==1200&&loaded.careerName==profile.careerName&&loaded.rewardedEvents.Contains("GH-preserved-reward"),"private career credits/rewards retained");Need(loaded.transmissionMode==2&&loaded.clutchPath==profile.clutchPath&&loaded.clutchRest==1&&loaded.clutchFull==-1&&loaded.hPatternEnabled&&loaded.hPatternGearPaths[2]==profile.hPatternGearPaths[2],"wheel manual prefs roundtrip");File.WriteAllText(path+".garage-roundtrip-diagnostic.json",new JObject{["scope"]="Read-only representations around the existing private synthetic Save/Load test. Original complete-garage equality assertion remains unchanged and still fails on a difference.",["expectedOriginalGarage"]=JObject.FromObject(garage),["saveInputGarage"]=ghSaveInput,["afterSaveInputGarage"]=JObject.FromObject(profile.garage),["rawStoredGarage"]=JObject.Parse(File.ReadAllText(path))["garage"],["loadedTypedGarage"]=JObject.FromObject(loaded.garage),["rawStoredFileSha256"]=Sha(path),["saveInputMutatedBySave"]=!JToken.DeepEquals(ghSaveInput,JObject.FromObject(profile.garage)),["loadedWholeGarageEqual"]=JToken.DeepEquals(JObject.FromObject(loaded.garage),JObject.FromObject(garage))}.ToString());Need(JToken.DeepEquals(JObject.FromObject(loaded.garage),JObject.FromObject(garage)),"whole ownership/upgrades/physical condition save roundtrip");
    var damaged=garage.Clone();damaged.Active.damage=20;damaged.Active.physicalState.tyres[0].punctured=true;damaged.Active.physicalState.tyres[0].wear=.4f;damaged.Active.physicalState.tyres[0].gasFraction=.4f;
    var repair=GarageRules.Repair(damaged,1200);Need(repair!=null&&repair.Credits==1200&&repair.Garage.Active.damage==0&&repair.Garage.Active.id==garage.Active.id&&repair.Garage.cars.Count==garage.cars.Count,"existing free repair/ownership semantics");Need(!repair.Garage.Active.physicalState.tyres[0].punctured&&repair.Garage.Active.physicalState.tyres[0].wear==0&&repair.Garage.Active.physicalState.tyres[0].gasFraction==1,"actual mechanical tyre repair");Need(Enumerable.Range(0,6).All(i=>repair.Garage.Active.Level(i)==garage.Active.Level(i)),"repair retains every paid hardware level");
    return new JObject{["privateSavePath"]=path,["profileSha256"]=Sha(path),["wholeGarageRoundtrip"]=true,["manualPrefsRoundtrip"]=true,["freeRepairApi"]=true,["uiRepairPurchaseVerified"]=false};
   }finally{PlayerProfile.StorageOverride=previous;}
  }
  static JObject Channels(GameSession session)
  {
   var c=session.Car;var b=c.Body;return new JObject{["profile"]=JsonUtility.ToJson(session.Profile),["position"]=new JArray(b.position.x,b.position.y,b.position.z),["rotation"]=new JArray(b.rotation.x,b.rotation.y,b.rotation.z,b.rotation.w),["velocity"]=new JArray(b.linearVelocity.x,b.linearVelocity.y,b.linearVelocity.z),["angularVelocity"]=new JArray(b.angularVelocity.x,b.angularVelocity.y,b.angularVelocity.z),["mass"]=b.mass,["damping"]=b.linearDamping,["setup"]=c.PhysicalSetupIdentity,["motion"]=JObject.FromObject(Field(c,"physicalMotion")),["tyres"]=JObject.FromObject(c.SnapshotPhysicalState()),["input"]=new JArray(session.Input.Steer,session.Input.Throttle,session.Input.Brake,session.Input.Handbrake),["fixedDelta"]=Time.fixedDeltaTime,["timescale"]=Time.timeScale};
  }
  static JObject Strict67(GameSession session,WorldBuilder world,Car car)
  {
   Need(Sha(Seed)==SeedSha,"immutable exact native67 seed");var original=JObject.Parse(File.ReadAllText(Seed));Need((int)original["completedLearningLaps"]==67,"exact original67 clean laps");Need((string)original["routeFingerprint"]==RacingDriverV2.Fingerprint(world.Route),"same exact native source route");var before=Channels(session);var driver=new RacingDriverV2(.9,.9);driver.RestoreCheckpoint(session,world.Route,original);var after=driver.ExportCheckpoint();Need(JToken.DeepEquals(before,Channels(session)),"strict restore writes no physical/input/profile/time channels");
   foreach(string name in new[]{"profile","completedLearningLaps","gripMemory","yawResponseGain","brakeGain","speedUseMultiplier","traceBriefState"})Need(JToken.DeepEquals(original[name],after[name]),"all starting general knowledge retained "+name);
   var a=(JObject)original["cornerLearningV1"];var b=(JObject)after["cornerLearningV1"];Need(JToken.DeepEquals(a["entries"],b["entries"]),"all old keyed corner entries retained");var records=(JArray)a["learner"]["records"];var newRecords=(JArray)b["learner"]["records"];Need(newRecords.Count>=records.Count,"old record count retained");for(int i=0;i<records.Count;i++)Need(JToken.DeepEquals(records[i],newRecords[i]),"old history prefix "+i);
   foreach(JObject state in (JArray)a["learner"]["states"]){var candidates=((JArray)b["learner"]["states"]).OfType<JObject>().Where(x=>(string)x["context"]==(string)state["context"]&&(string)x["corner"]==(string)state["corner"]).ToArray();Need(candidates.Length==1&&JToken.DeepEquals(state,candidates[0]),"entire old corner state retained");}
   var events=(JArray)original["events"];var newEvents=(JArray)after["events"];Need(newEvents.Count>=events.Count,"old event count retained");for(int i=0;i<events.Count;i++)Need(JToken.DeepEquals(events[i],newEvents[i]),"old event prefix "+i);
   if(car.Model!=0)Need((bool)b["calibrationQualified"]==false&&(string)a["activeContext"]!=(string)b["activeContext"],"other car receives fresh contextual calibration, no relabelled Brook knowledge");Need(Sha(Seed)==SeedSha,"original67 never rewritten/re-signed");
   return new JObject{["seedFileSha256"]=SeedSha,["retainedCleanLaps"]=67,["oldRecords"]=records.Count,["oldWholeStates"]=((JArray)a["learner"]["states"]).Count,["oldEntries"]=((JObject)a["entries"]).Count,["newCarContextCalibrationQualified"]=b["calibrationQualified"],["allOldKnowledgePreserved"]=true};
  }
  static JObject RuntimeAndKnowledge(Car cohort,GarageState garage,PhysicalPowertrainConfig config,WorldBuilder world)
  {
   var root=new GameObject("GH inactive actual car "+cohort.Id);root.SetActive(false);
   try
   {
    var session=root.AddComponent<GameSession>();var actor=new GameObject("GH actual actor");actor.transform.SetParent(root.transform,false);typeof(GameSession).GetMethod("AddBootCollider",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{actor,false});Need(actor.GetComponent<BoxCollider>()!=null,"Actual ordinary player factory supplies the chassis before tuning and supplemental wheel recording");actor.AddComponent<Rigidbody>();var car=actor.AddComponent<VehicleController>();Call(car,"Awake");var visual=actor.AddComponent<CarVisual>();visual.Build(Color.red,true,cohort.Model);car.Visual=visual;
    var profile=new PlayerProfile{garage=garage.Clone(),credits=1200};var input=actor.AddComponent<DriverInput>();input.Profile=profile;car.Input=input;Set(session,"Car",car);Set(session,"Profile",profile);Set(session,"Input",input);Set(session,"World",world);car.ApplyTuning(profile.garage.Active);
    Need(car.PhysicalModelActive&&car.PhysicalTrackDriverSupported&&car.Metrics.Model==cohort.Model,"exact supported actual car");Need(Math.Abs(car.Body.mass-GarageRules.Catalogue[cohort.Model].Mass)<.01&&car.Body.linearDamping==0,"actual factory mass and no duplicate body drag");Need(car.PhysicalSetupIdentity.StartsWith(config.Identity+"|",StringComparison.Ordinal),"actual configured powertrain matches exported definition");Need(car.PhysicalABSFactoryEnabled==config.AbsEnabled&&Math.Abs(car.PhysicalFrontBrakeBias-(cohort.Model==3?profile.garage.Active.raceSetup.brakeBias:config.FixedFrontBrakeBias))<.0001,"actual ABS/brake bias hardware");
    float aero=PhysicalAerodynamics.EffectiveCoefficient(config.BaseAeroForceCoefficient,cohort.Model==3,cohort.Model==3?car.RaceSetup.frontWing:0,cohort.Model==3?car.RaceSetup.rearWing:0);Need(car.PhysicalAeroForceCoefficient==aero,"actual single aero coefficient");float down=cohort.Model==3?(.8f+car.RaceSetup.frontWing)+(1+car.RaceSetup.rearWing):cohort.Model<4?1.1f:0;Need(car.PhysicalDownforceCoefficient==down,"actual downforce is car appropriate, none for imports");var capability=new BrookVehicleCapabilityV2(car);Need(capability.AeroForceCoefficient==aero&&capability.DownforceCoefficient==down&&capability.MassKg==car.Body.mass,"AI reads same actual drag/downforce/mass");Need(Math.Abs(capability.BrakeForcePerUnitNewtons-config.BrakeForcePerUnitNewtons*car.BrakeFactor)<.1,"AI reads actual per-car brake force");
    profile.transmissionMode=0;Need(!(bool)Call(car,"RouteHumanTransmissionInput")&&car.PhysicalAutomatic&&!car.PhysicalRequestedGear.HasValue,"runtime automatic selection owner");string auto=car.PhysicalSetupIdentity;
    profile.transmissionMode=1;Set(input,"SelectedGear",2);Need((bool)Call(car,"RouteHumanTransmissionInput")&&!car.PhysicalAutomatic&&car.PhysicalRequestedShiftAssistance&&car.PhysicalClutchAssistance&&car.PhysicalRequestedGear==2,"runtime semi requested gear and assist");string semi=car.PhysicalSetupIdentity;
    profile.transmissionMode=2;Set(input,"ClutchPedal",1f);Set(input,"StartEngineHeld",false);
    for(int gear=-1;gear<=config.GearCount;gear++){Set(input,"SelectedGear",gear);Need((bool)Call(car,"RouteHumanTransmissionInput")&&!car.PhysicalAutomatic&&!car.PhysicalRequestedShiftAssistance&&!car.PhysicalClutchAssistance&&car.PhysicalRequestedGear==gear&&car.PhysicalClutchEngagement==0,"every available manual gear routed with exact open clutch");}
    string manual=car.PhysicalSetupIdentity;Need(manual!=auto&&manual!=semi&&auto!=semi,"three distinct actual setup identities");Set(input,"SelectedGear",1);Set(input,"ClutchPedal",.4f);Call(car,"RouteHumanTransmissionInput");Need(Mathf.Abs(car.PhysicalClutchEngagement-.6f)<1e-7,"partial pedal exact actual engagement");Set(input,"StartEngineHeld",true);Set(input,"ClutchPedal",0f);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalStartRequested&&car.PhysicalClutchEngagement==1,"manual start request never takes pedal ownership");
    Set(input,"SelectedGear",config.GearCount+1);Call(car,"RouteHumanTransmissionInput");Need(car.PhysicalRequestedGear==car.PhysicalGear&&car.PhysicalTransmissionStatus.Contains("unavailable"),"unavailable ratio visibly refused without substitution");Set(input,"SelectedGear",0);Call(car,"RouteHumanTransmissionInput");Need(!(bool)Call(car,"TransmissionPowerCanReleaseParking"),"neutral rev does not release parking");Set(input,"SelectedGear",1);Set(input,"ClutchPedal",1f);Call(car,"RouteHumanTransmissionInput");Need(!(bool)Call(car,"TransmissionPowerCanReleaseParking"),"open manual clutch does not unpark");
    input.enabled=false;car.UseAutomaticTransmissionForDriver();Need(profile.transmissionMode==2&&car.PhysicalAutomatic&&car.PhysicalClutchAssistance,"AI takeover preserves saved manual preference");var knowledge=Strict67(session,world,cohort);
    return new JObject{["actualMassKg"]=car.Body.mass,["actualAeroNPerMpsSquared"]=aero,["actualDownforceNPerMpsSquared"]=down,["actualAbs"]=car.PhysicalABSFactoryEnabled,["actualFrontBrakeBias"]=car.PhysicalFrontBrakeBias,["allAvailableManualGearsRouted"]=config.GearCount,["unavailableGearRefused"]=true,["autoSemiManualDistinct"]=true,["strict67Knowledge"]=knowledge};
   }finally{UnityEngine.Object.DestroyImmediate(root);}
  }
  public static JObject RunContracts()
  {
   checks=0;attempted=new JArray();Need(!Application.isPlaying&&UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"fresh inactive Unity/Mono only");Need(Sha(Seed)==SeedSha&&Sha(RouteSource)==RouteSha,"immutable native67 and route source pins");
   string temp=Path.Combine(Path.GetTempPath(),"EarthUnscriptedGHQualification-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);var cars=Admit(temp);var worldRoot=new GameObject("GH inactive exact native route");worldRoot.SetActive(false);
   try
   {
    var world=worldRoot.AddComponent<WorldBuilder>();var method=typeof(GeoRegion).GetMethod("FromCachedSource",BindingFlags.Static|BindingFlags.NonPublic);world.PrepareRegionGeometry((GeoRegion)method.Invoke(null,new object[]{File.ReadAllText(RouteSource)}));var reports=new JArray();
    foreach(var car in cars)foreach(int level in new[]{0,3})
    {
     var record=new JObject{["id"]=car.Id,["model"]=car.Model,["archiveSha256"]=car.Archive,["level"]=level,["status"]="running"};attempted.Add(record);var garage=Fixture(car,level,out var ledger);var owned=garage.Active;var config=RuntimeQaSilverstoneComparison.OtherCarConfig(owned);activeFrontBrakeBias=car.Model==3?owned.raceSetup.brakeBias:config.FixedFrontBrakeBias;record["solverFrontBrakeBias"]=activeFrontBrakeBias;
     Need(config.GearCount==(car.Model==0?5:car.Id=="earthunscripted.vw-splittie"?4:car.Id=="earthunscripted.hekla-formula-offroad"?3:6),"car-appropriate actual gear count");Need(config.IdleRpm>0&&config.LimiterRpm>config.UpshiftRpm&&config.UpshiftRpm>config.DownshiftRpm,"car-specific idle/limiter/selection bounds");
     record["specification"]=RuntimeQaSilverstoneComparison.OtherCarSpecification(owned);record["fixtureLedger"]=ledger;
     record["stage"]="observer isolation/internal coupling";Debug.Log("GH CASE START "+car.Id+" level="+level+" stage="+record["stage"]);record["observerIsolationAndInternalCoupling"]=ObserverContracts(car,owned,config);
     record["stage"]="physical transmission modes";Debug.Log("GH CASE STAGE "+car.Id+" level="+level+" stage="+record["stage"]);record["physicalTransmissionModes"]=Modes(car,owned,config);
     record["stage"]="runtime routing and strict67 knowledge";Debug.Log("GH CASE STAGE "+car.Id+" level="+level+" stage="+record["stage"]);record["runtimeAndKnowledge"]=RuntimeAndKnowledge(car,garage,config,world);
     record["stage"]="private saves and existing free repair";record["privateSaveAndRepairs"]=PrivateSaveAndRepairs(garage,Path.Combine(temp,"profile-"+car.Model+"-"+level+".json"));record["stage"]="completed";record["status"]="passed";reports.Add(record.DeepClone());Debug.Log("GH CASE PASS "+car.Id+" level="+level);
    }
    Need(Sha(Seed)==SeedSha&&Sha(RouteSource)==RouteSha,"original files unchanged after all cases");return new JObject{["status"]="passed",["checks"]=checks,["cases"]=reports,["temporaryPrivateDataRoot"]=temp,["physicalWheelHardwareVerified"]=false,["nativeTwoLapAcceptance"]=false,["scope"]="Actual inactive Unity/Mono API and prescribed-contact solver qualification only. Full mutable observer off/on bits, finite energy/Coulomb coupling, own hardware and three transmission modes, actual Library/purchases/save/free-repair APIs and strict native67 context restore. No native body/track/full regression/human wheel/performance/real-world calibration acceptance."};
   }finally{UnityEngine.Object.DestroyImmediate(worldRoot);}
  }
  public static void Run()
  {
   string output=Opt("-earthUnscriptedOtherCarReceipt");if(output==null||!Path.IsPathRooted(output)||File.Exists(output))throw new InvalidOperationException("Fresh absolute GH receipt required");int code=1;JObject report;
   try{report=RunContracts();report["normalPurchasePreservation"]=GQPurchasePreservationContracts.RunContracts();code=0;}catch(Exception error){if(error is TargetInvocationException&&error.InnerException!=null)error=error.InnerException;Debug.LogException(error);report=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString(),["attemptedCases"]=attempted,["nativeTwoLapAcceptance"]=false};}
   report["runtimeAssemblySha256"]=Sha(typeof(VehicleController).Assembly.Location);report["editorAssemblySha256"]=Sha(typeof(GHOtherCarQualification).Assembly.Location);report["unityVersion"]=Application.unityVersion;File.WriteAllText(output,report.ToString());EditorApplication.Exit(code);
  }
 }
}
