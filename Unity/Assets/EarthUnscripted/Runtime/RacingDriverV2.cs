using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Earth33.DriverResponse;
using EarthUnscripted.Core;
namespace EarthUnscripted {
public enum RacingDriverRoleV2 { Learner, InstructorReference }
// Ordinary-input driver: source/path, physical capability, perception and control are separate.
public sealed partial class RacingDriverV2 : ISilverstoneComparisonControl {
 public DriverResponseProfile Profile {get;private set;}
 FredDriverMind fredMind;
 bool namedLearningAllowed=true;
 readonly FredRecoveryCoordinator fredRecovery=new FredRecoveryCoordinator();
 bool haveFredProjection;float fredProjectionArc;
 readonly FredGripCheck gripCheck=new FredGripCheck();
 public bool GripCheckPending=>fredMind!=null&&!DeveloperTrackRun.RecoveryProofRequested&&!gripCheck.Finished;
 public JObject GripCheckDiagnostic=>fredMind!=null?gripCheck.Export():null;
 public JObject LocalLearningDiagnostic=>lineLearner?.Progress;
 public JObject RecoveryDiagnostic=>fredRecovery.Export();
 public void BeginPhysicalManoeuvre(){fredMind?.SuspendTyreEvidence();lineLearner?.SuspendForEnvironmentChange("Physical recovery manoeuvre; retained for comparable retest");}
 public void EndPhysicalManoeuvre(GameSession session){history.Clear();haveVelocity=false;previousSteer=0;previousThrottle=0;haveFredProjection=false;fredRecovery.Reset();fredPedals.Reset();steeringLoad.Reset();lineLearner?.SupportedRestProvenance();fredMind?.SuspendTyreEvidence();}
 public JObject ConditionsDiagnostic=>fredMind?.ConditionsSummary;
 double nextEnvironmentObservation;bool environmentTransitionDuringLap;double lastFredCollision=-1000;
 public bool IsExperiential=>fredMind!=null;
 public bool QuietObservedValidation=>lineLearner!=null&&lineLearner.IsObservedValidation;
 /// <summary>Apply explicit named-driver configuration after restoring its own knowledge.</summary>
 public void ApplyDriverDefinition(NamedDriverDefinition definition) {
  if(fredMind==null||IsInstructorReference)throw new InvalidOperationException("Named learner required");
  string before=JObject.FromObject(Profile.Snapshot()).ToString(Newtonsoft.Json.Formatting.None);
  fredMind=fredMind.ApplyDefinition(definition);Profile=fredMind.Response;namedLearningAllowed=!definition.Frozen;
  string after=JObject.FromObject(Profile.Snapshot()).ToString(Newtonsoft.Json.Formatting.None);
  if(before!=after&&adaptive!=null)adaptive=adaptive.ForkForProfile(after);
 }
 public void EnableExperientialDriver(uint seed=2033){if(IsInstructorReference||completedLaps!=0)throw new InvalidOperationException("Fresh learner configuration required");fredMind=new FredDriverMind(.9,seed);Profile=fredMind.Response;}
 public readonly RacingDriverRoleV2 Role;public bool IsInstructorReference=>Role==RacingDriverRoleV2.InstructorReference;
 RacingTrajectoryV2 trajectory,referenceTrajectory;CircuitLineLearner lineLearner;
 static readonly bool CornerStrategiesRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedCornerStrategies")>=0;
 RoutePath route;IRacingVehicleCapabilityV2 vehicle;readonly RacingGripObserverV2 grip=new RacingGripObserverV2();GripObserverSnapshot observed;
 readonly List<Sense> history=new List<Sense>();readonly JArray events=new JArray();bool learning;int completedLaps;
 readonly FredPedalControl fredPedals=new FredPedalControl();
 float speedUseMultiplier=1;JObject traceBriefState;
 float lastCalibrationSteerRadians,heldCalibrationSeconds;
 EngineerDrivingStyle lastEngineerStyle;
 public float SpeedUseMultiplier=>speedUseMultiplier;
 public JObject TraceBriefState=>traceBriefState==null?null:(JObject)traceBriefState.DeepClone();
 double clock;float previousSteer,previousThrottle,yawGain=1,brakeGain=24,age,setupAge,tyre=1,envelopeGrip=1,maximumError;int samples;
 Vector3 previousVelocity;bool haveVelocity;string setup;RacingTrajectoryV2.Options capabilities;float envelopeDamage=float.NaN;
 struct Sense {public double Time;public Vector3 P,V,Forward;public float Yaw,Steering,Beta,Rear,Command,Lat,Long;public bool TyreEvidenceUsable;public float PoweredSlip;public bool BrakingAtLimit;public bool[] Contacts;public OrdinaryTractionObservation Traction;public SteeringFeelObservation Feel;}
 public RacingDriverV2(double skill=.9,double naturalAbility=.9,RacingDriverRoleV2 role=RacingDriverRoleV2.Learner){if(!Enum.IsDefined(typeof(RacingDriverRoleV2),role))throw new ArgumentException("Unknown driver role");Role=role;Profile=DriverResponseProfile.Create(skill,naturalAbility);}
 public void BeginUnmeasuredCalibrationApproach(){adaptive?.SuspendForUnmeasuredApproach();lineLearner?.Suspend();}
 public double PlannedLapLength=>trajectory?.Length??0;public int CompletedLearningLaps=>completedLaps;
 static float EffectiveVehicleGrip(VehicleController c)=>c.PhysicalModelActive?c.PhysicalGripMultiplier:c.Grip;
 static float F(double v)=>(float)v;static float WrapAngle(float v)=>Mathf.Repeat(v+Mathf.PI,Mathf.PI*2)-Mathf.PI;
 static Vector3 Flat(Vector3 v){v.y=0;return v;}
 static string Setup(GameSession s){var c=s.Car;return c.Metrics.Model+"|"+c.PowerFactor.ToString("R",CultureInfo.InvariantCulture)+"|"+c.SpeedLimit.ToString("R",CultureInfo.InvariantCulture)+"|"+c.TyreFactor.ToString("R",CultureInfo.InvariantCulture)+"|"+c.BrakeFactor.ToString("R",CultureInfo.InvariantCulture)+"|"+c.Body.mass.ToString("R",CultureInfo.InvariantCulture)+"|"+c.SpringFactor.ToString("R",CultureInfo.InvariantCulture)+"|"+c.DamperFactor.ToString("R",CultureInfo.InvariantCulture)+"|"+c.PhysicalSetupIdentity;}
 RacingTrajectoryV2.Options Options(GameSession s,float effective) {
  var c=s.Car;float margin=fredMind!=null?1:Profile.IsIdealProfile?1:F(.80+.18*Profile.Skill);
  return new RacingTrajectoryV2.Options{AllowCircuitKerbs=DrivingCorridorAllowance.CanVehiclePlanKerbs(s.World.Route,c),HalfCarWidth=vehicle.HalfBodyWidthMetres,HalfTrackMetres=c.Metrics.Track*.5f,HalfWheelbaseMetres=c.Metrics.Wheelbase*.5f,HalfTyreWidthMetres=Mathf.Max(c.Metrics.TyreWidthAt(0),c.Metrics.TyreWidthAt(1))*.5f,Grip=Mathf.Max(.0001f,effective)*margin*speedUseMultiplier*speedUseMultiplier,LateralAcceleration=9.81f,BrakeAcceleration=Mathf.Min(vehicle.BrakeForcePerUnitNewtons/vehicle.MassKg,Mathf.Min(10,brakeGain*.42f)),MassKg=c.Body.mass,LinearDampingPerSecond=vehicle.LinearDampingPerSecond,AeroForceCoefficient=vehicle.AeroForceCoefficient,SpeedLimit=c.SpeedLimit,MaximumDriveForce=8600*c.PowerFactor,DriveForceTaperSpeed=c.SpeedLimit,DownforceCoefficient=vehicle.DownforceCoefficient,TyreFrictionScale=1.05f,RearDriveFraction=.5f,DriveForce=vehicle.DriveForceNewtons,PowerWatts=8600*c.PowerFactor*c.SpeedLimit*.25f};
 }
 public void BeginLap(GameSession s,RoutePath r,bool learn,int index) {
  if(!s.Car.PhysicalTrackDriverSupported)throw new InvalidOperationException("V2 requires an active supported physical car; imported qualification requires the pinned current 2.0.0/rev4 bundled packs");
  bool fresh=route!=r||vehicle==null;learning=learn&&!IsInstructorReference&&namedLearningAllowed;samples=0;maximumError=0;
  if(fresh){haveFredProjection=false;haveVelocity=false;history.Clear();fredPedals.Reset();steeringLoad.Reset();previousSteer=Mathf.Clamp(s.Input.Steer,-1,1);previousThrottle=Mathf.Clamp01(s.Input.Throttle);}
  vehicle=new BrookVehicleCapabilityV2(s.Car);
  string next=Setup(s);tyre=s.Car.PhysicalModelActive?1:Mathf.Max(.0001f,s.Car.TyreFactor);
  if(fredMind!=null)
  {
   ObserveDriverEnvironment(s.Car);environmentTransitionDuringLap=false;
   Profile=fredMind.Response;
  }
  float prior=Mathf.Max(.0001f,EffectiveVehicleGrip(s.Car));float effective=fredMind!=null?fredMind.GripEstimate:observed==null?prior:Mathf.Min(prior,F(observed.EffectiveGrip));
  capabilities=Options(s,effective);
  if(route!=r){route=r;trajectory=referenceTrajectory=RacingTrajectoryV2.Build(r,capabilities);events.Add(new JObject{["event"]="newContinuousTrajectory",["sourceLength"]=r.Length,["profile"]=JObject.FromObject(Profile.Snapshot())});}
  else trajectory.RefreshSpeedEnvelope(capabilities);
  if(setup!=next){events.Add(new JObject{["event"]="vehicleCapabilityObserved",["setup"]=next,["trackMemoryRetained"]=true});setup=next;}
  if((CornerStrategiesRequested||fredMind!=null)&&!IsInstructorReference)
  {
   if(lineLearner==null)lineLearner=new CircuitLineLearner(null,fredMind!=null);
   string conditions=fredMind!=null?setup+"|tyre-weather:"+fredMind.PaceContext:setup+"|"+s.Car.SurfaceWetness.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceIce.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceSnow.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.SurfaceFrost.ToString("R",CultureInfo.InvariantCulture)+"|"+s.Car.PhysicalAmbientTemperatureC.ToString("R",CultureInfo.InvariantCulture);
   if(fredMind!=null)conditions+="|lateral-control:"+FredSteeringControl.Recipe+"|engineer-style:"+(s.Car.Engineering?.DrivingStyle??EngineerDrivingStyle.Normal);
   trajectory=lineLearner.Begin(r,referenceTrajectory,capabilities,conditions,learning);
  }
  envelopeGrip=effective;envelopeDamage=s.Car.Damage;age=0;
  if(!IsInstructorReference){if(adaptive==null)adaptive=new AdaptiveCornerSession(JObject.FromObject(Profile.Snapshot()).ToString(Newtonsoft.Json.Formatting.None));adaptive.Begin(s,r,trajectory,setup,index,learning&&!CornerStrategiesRequested&&fredMind==null,yawGain.ToString("R",CultureInfo.InvariantCulture)+"|"+brakeGain.ToString("R",CultureInfo.InvariantCulture)+"|"+speedUseMultiplier.ToString("R",CultureInfo.InvariantCulture)+"|"+JObject.FromObject(grip.ExportState()).ToString(Newtonsoft.Json.Formatting.None));}
 }
 void ObserveDriverEnvironment(VehicleController car)
 {
  var oldPaceContext=fredMind.PaceContext;var change=fredMind.ObserveEnvironment(car.ReadFredEnvironment());nextEnvironmentObservation=clock+.25;
  if(change.MacroChange||!change.FirstInspection&&oldPaceContext!=fredMind.PaceContext)
  {
   environmentTransitionDuringLap=true;
   lineLearner?.SuspendForEnvironmentChange("Tyre service, specification, thermal/wear phase or visible weather changed; retained for comparable retest");
   events.Add(new JObject{["event"]="tyreWeatherReassessment",["paceContextChanged"]=oldPaceContext!=fredMind.PaceContext,["fitChanged"]=change.FitChanged,["specificationChanged"]=change.SpecificationChanged,["weatherChanged"]=change.WeatherChanged,["expectedGrip"]=change.ExpectedGrip,["knowledgeRetained"]=true});
  }
 }
 public SilverstoneComparisonCommand Step(GameSession s,RoutePath r,float sourceStation,float dt) {
  var c=s.Car;if(c.Engineering){c.Engineering.AcceptAiAdviceIfSettled();if(c.Engineering.DrivingStyle!=lastEngineerStyle){lineLearner?.SuspendForEnvironmentChange("Engineer driving approach changed; compare within the new approach");environmentTransitionDuringLap=true;lastEngineerStyle=c.Engineering.DrivingStyle;}}vehicle=new BrookVehicleCapabilityV2(c);if(trajectory==null)throw new InvalidOperationException("BeginLap before control");dt=Mathf.Clamp(dt,.001f,.05f);clock+=dt;age+=dt;samples++;
  if(fredMind!=null&&clock>=nextEnvironmentObservation)ObserveDriverEnvironment(c);
  Vector3 velocity=Flat(c.Body.linearVelocity),forward=Flat(c.Body.rotation*Vector3.forward).normalized;float speed=velocity.magnitude;
  float beta=speed>1?Mathf.Atan2(Vector3.Dot(velocity,c.Body.rotation*Vector3.right),Vector3.Dot(velocity,forward)):0;
  Vector3 acceleration=haveVelocity?(c.Body.linearVelocity-previousVelocity)/dt-Physics.gravity:Vector3.zero;previousVelocity=c.Body.linearVelocity;haveVelocity=true;
  float lat=Vector3.Dot(acceleration,Vector3.Cross(Vector3.up,forward)),lon=Vector3.Dot(acceleration,forward);float rear=Mathf.Max(Mathf.Abs(c.WheelSlip[0]),Mathf.Abs(c.WheelSlip[2]));
  var contacts=new bool[4];for(int i=0;i<4;i++)contacts[i]=c.WheelGrounded[i];
  var traction=c.PhysicalModelActive?new OrdinaryTractionObservation(TractionWheel(c,0),TractionWheel(c,1),TractionWheel(c,2),TractionWheel(c,3),s.Input.Throttle>.02f&&s.Input.Brake<=.02f&&c.PhysicalGear>0&&c.PhysicalClutchTorqueNm>0,EffectiveVehicleGrip(c)*1.05):default(OrdinaryTractionObservation);
  history.Add(new Sense{Time=clock,P=c.Body.position,V=velocity,Forward=forward,Yaw=c.Body.angularVelocity.y,Steering=c.Steering*Mathf.Deg2Rad,Beta=beta,Rear=rear,Command=s.Input.Steer,Lat=lat,Long=lon,TyreEvidenceUsable=FredGripEvidenceWindow.MotionConsistent(c.FredSettledTyreContacts,clock-lastFredCollision<.6,acceleration.y+Physics.gravity.y,lat,speed,c.Body.angularVelocity.y),PoweredSlip=s.Input.Throttle>.1f&&s.Input.Brake<.05f?Mathf.Max(0,c.PhysicalLongitudinalSlip[0],c.PhysicalLongitudinalSlip[2]):0,BrakingAtLimit=s.Input.Brake>.2f&&BrakingLimit(c),Contacts=contacts,Traction=traction,Feel=fredMind!=null?FredSteeringFeel.Read(c):default(SteeringFeelObservation)});
  while(history.Count>2&&history[1].Time<clock-1)history.RemoveAt(0);
  double wantedTime=clock-Profile.PerceptionDelaySeconds;int sensed=0;while(sensed+1<history.Count&&history[sensed+1].Time<=wantedTime)sensed++;
  var felt=SenseAt(wantedTime);
  float feelDelay=fredMind!=null?FredSteeringFeel.FeelDelaySeconds(c.Body.mass,c.Metrics.SpringRate*c.SpringFactor,F(Profile.NaturalAbility),F(Profile.Skill)):F(Profile.PerceptionDelaySeconds);
  var feel=fredMind!=null?SenseAt(clock-feelDelay):felt;
  if(fredMind!=null)steeringLoad.Observe(feel.Feel,dt);
  Vector3 perceived=felt.P;float yaw=Mathf.Atan2(felt.Forward.x,felt.Forward.z),rate=felt.Yaw,steering=felt.Steering;
  float wheelbase=vehicle.WheelbaseMetres,steerLimit=vehicle.SteeringLimitRadians(speed);
  // Predict the delayed observation using commands already sent, not future perfect state.
  int control=sensed;
  float controlBeta=beta;
  if(fredMind!=null)
  {
   AdvanceVisualAnchor(felt,feel,out perceived,out yaw);
   controlBeta=feel.Beta;
   rate=feel.Yaw;
   steering=feel.Steering;
  }
  else for(double t=felt.Time;t<clock-.00001;) {
   float h=(float)Math.Min(.02,clock-t);while(control+1<history.Count&&history[control+1].Time<=t)control++;
   steering=Mathf.MoveTowards(steering,history[control].Command*steerLimit,vehicle.SteeringRateRadiansPerSecond*h);
   float desiredYaw=yawGain*Mathf.Max(0,Flat(felt.V).magnitude)*Mathf.Tan(steering)/wheelbase;rate=Mathf.Lerp(rate,desiredYaw,h/(.16f+h));yaw+=rate*h;
   perceived+=new Vector3(Mathf.Sin(yaw+felt.Beta),0,Mathf.Cos(yaw+felt.Beta))*felt.V.magnitude*h;t+=h;
  }
  float lateral,separation;
  float station=fredMind!=null&&haveFredProjection?trajectory.ProjectNear(perceived,fredProjectionArc,Mathf.Max(35,speed*3),20,out lateral,out separation):trajectory.Project(perceived,out lateral,out separation);
  if(fredMind!=null){if(separation>120)station=trajectory.Project(perceived,out lateral,out separation);fredProjectionArc=station;haveFredProjection=true;}
  maximumError=Mathf.Max(maximumError,Mathf.Abs(lateral));
  float curvature=trajectory.CurvatureAt(station),wantedLat=speed*speed*Mathf.Abs(curvature);
  string surface=c.RoadSurface?"paved":"loose",condition=c.SurfaceIce>.05f?"ice":c.SurfaceSnow>.1f?"snow":c.SurfaceFrost>.1f?"frost":c.SurfaceWetness>.15f?"wet":c.SurfaceWetness>.03f?"damp":"dry";
  tyre=c.PhysicalModelActive?1:Mathf.Max(.0001f,c.TyreFactor);
  if(fredMind!=null)
  {
   int supported=0;foreach(bool contact in feel.Contacts)if(contact)supported++;
   float downforce=vehicle.DownforceCoefficient*speed*speed/c.Body.mass;
   fredMind.Observe(clock,dt,sourceStation,speed,feel.Lat,feel.Long,feel.Beta,feel.Yaw,speed*trajectory.CurvatureAt(station),feel.PoweredSlip,supported,s.Input.Brake>.15f,learning,downforce,feel.TyreEvidenceUsable,feel.BrakingAtLimit,steeringLoad.Warning>.1f);
   observed=new GripObserverSnapshot{SurfaceContext=surface+"/"+condition,EstimatedGrip=fredMind.GripEstimate,EffectiveGrip=fredMind.GripEstimate,ModelGripPrior=fredMind.GripEstimate,SetupGripScale=1,LocalTractionDemandScale=1,GroundedWheelCount=supported,Reason="FredDelayedMotionBelief_noExactMu"};
  }
  else if(IsInstructorReference||RetainedCalibrationFrozen) {
   int supported=0;foreach(bool contact in felt.Contacts)if(contact)supported++;
   float reactiveTraction=supported>=3&&s.Input.Throttle>.1f&&felt.Rear>.1f?Mathf.Clamp(1/(1+2*(felt.Rear-.1f)),.25f,1):1;
   observed=new GripObserverSnapshot{SurfaceContext=surface+"/"+condition,EstimatedGrip=Mathf.Max(.0001f,EffectiveVehicleGrip(c))/tyre,EffectiveGrip=Mathf.Max(.0001f,EffectiveVehicleGrip(c)),ModelGripPrior=Mathf.Max(.0001f,EffectiveVehicleGrip(c))/tyre,SetupGripScale=tyre,LocalTractionDemandScale=reactiveTraction,GroundedWheelCount=supported,Reason="FixedInstructorCurrentStateFeedback"};
  } else observed=grip.Update(new GripObservation{DeltaTimeSeconds=dt,ModelGripPrior=Mathf.Max(.0001f,EffectiveVehicleGrip(c))/tyre,SetupGripScale=tyre,SurfaceContext=(contacts[0]&&contacts[1]&&contacts[2]&&contacts[3]||observed==null)?surface+"/"+condition:observed.SurfaceContext,GroundedWheels=felt.Contacts,RearSyntheticSlip=felt.Rear,BodySideslipRadians=felt.Beta,MeasuredLateralAccelerationMps2=felt.Lat,MeasuredLongitudinalAccelerationMps2=felt.Long,DemandedLateralAccelerationMps2=wantedLat,DemandedLongitudinalAccelerationMps2=(s.Input.Throttle*vehicle.DriveForceNewtons(speed)-s.Input.Brake*vehicle.BrakeForcePerUnitNewtons)/c.Body.mass,Throttle=s.Input.Throttle,Brake=s.Input.Brake});
  float effective=fredMind!=null?fredMind.GripEstimate:Mathf.Min(Mathf.Max(.0001f,EffectiveVehicleGrip(c)),F(observed.EffectiveGrip));setupAge+=dt;string nextSetup=setup;if(setupAge>=.1f){nextSetup=Setup(s);setupAge=0;}
  // A new current motor snapshot is captured above. Refresh its held
  // trajectory delegate when engine condition changes, without changing the
  // persistent setup/knowledge context or turning feedback into learning.
  if(nextSetup!=setup||c.Damage!=envelopeDamage||age>=.5f&&Mathf.Abs(effective-envelopeGrip)>.01f) {capabilities=Options(s,effective);trajectory.RefreshSpeedEnvelope(capabilities);envelopeGrip=effective;envelopeDamage=c.Damage;age=0;setup=nextSetup;}
  // Learn steering response only from sustained same-sign steering/rotation, never force changes.
  float calibrationSteer=c.Steering*Mathf.Deg2Rad;
  float calibrationSlew=Mathf.Abs(calibrationSteer-lastCalibrationSteerRadians)/dt;
  lastCalibrationSteerRadians=calibrationSteer;
  heldCalibrationSeconds=calibrationSlew<.08f?heldCalibrationSeconds+dt:0;
  bool calibrationSettled=fredMind==null||heldCalibrationSeconds>.35f;
  float geometricYaw=speed*Mathf.Tan(calibrationSteer)/wheelbase;
  if(!IsInstructorReference&&!RetainedCalibrationFrozen&&calibrationSettled&&speed>8&&Mathf.Abs(geometricYaw)>.12f&&Mathf.Abs(beta)<.06f&&rear<.1f&&geometricYaw*c.Body.angularVelocity.y>0) {
   float ratio=c.Body.angularVelocity.y/geometricYaw;if(ratio>.45f&&ratio<1.5f)yawGain=Mathf.Lerp(yawGain,ratio,dt/(3+dt));
  }
  float cap=1.05f*effective*(9.81f+vehicle.DownforceCoefficient*speed*speed/c.Body.mass);
  float nominal=FeedbackSteering(station,perceived,yaw,controlBeta,rate,speed,wheelbase);
  float best=nominal,bestCost=fredMind!=null?0:float.PositiveInfinity;
  // Fred's old fixed +/-3-degree search could overwhelm the small correction
  // needed at high speed. Use the delay-aware damped controller directly;
  // the existing geometric trajectory and learned line/pace planner remain.
  if(fredMind==null)for(int choice=-3;choice<=3;choice++) {
   float bias=choice*.018f;float cost=PredictCost(station,perceived,yaw,beta,rate,steering,speed,wheelbase,cap,bias,nominal,steerLimit);
   if(cost<bestCost){bestCost=cost;best=Mathf.Clamp(nominal+bias,-steerLimit,steerLimit);}
  }
  if(fredMind!=null)best=steeringLoad.EaseIncreasingSteer(best,feel.Steering);
  if(SteeringAuditRequested)steeringAudit=new JObject{["visualAgeSeconds"]=clock-felt.Time,["feelAgeSeconds"]=clock-feel.Time,["predictedPosition"]=new JArray(perceived.x,perceived.y,perceived.z),["predictedHeading"]=yaw,["feelBeta"]=controlBeta,["feelYaw"]=rate,["feelSteering"]=feel.Steering,["nominalRadians"]=nominal,["selectedRadians"]=best,["previewCurvature"]=trajectory.CurvatureAt(station+speed*.14f),["bodyYawRate"]=c.Body.angularVelocity.y,["bodyInertiaY"]=c.Body.inertiaTensor.y,["queuedYawTorque"]=c.DiagnosticQueuedTorque.y,["feelEffortNm"]=feel.Feel.EffortNm,["feelSlipAngle"]=feel.Feel.SlipAngleRadians,["loadWarning"]=steeringLoad.Warning};
  WriteTrajectoryAudit();
  float desiredSteer=Mathf.Clamp(best/Mathf.Max(.01f,steerLimit),-1,1);
  // Precision is target resolution, not injected random wobble or changed car grip.
  if(!Profile.IsIdealProfile){float resolution=F(.0003+(1-Profile.Precision)*.015);desiredSteer=Mathf.Round(desiredSteer/resolution)*resolution;}
  float response=Profile.IsIdealProfile?1:dt/(F(Profile.ControlTimeConstant)+(c.Engineering?.DrivingStyle==EngineerDrivingStyle.SmoothInputs ? .03f : 0)+dt);previousSteer=Mathf.Clamp(Mathf.Lerp(previousSteer,desiredSteer,response),-1,1);
  float plannedTarget=trajectory.SpeedAt(station);
  if(c.Engineering)plannedTarget=Mathf.Min(plannedTarget,c.Engineering.PitApproachSpeedCap(r));
  if(c.Engineering?.DrivingStyle==EngineerDrivingStyle.EarlierBraking)plannedTarget=Mathf.Min(plannedTarget,trajectory.SpeedAt(station+speed*.15f));
  float target=plannedTarget*Mathf.Sqrt(Mathf.Min(1,effective/Mathf.Max(.0001f,envelopeGrip)));
  if(fredMind!=null)target*=fredMind.PaceAt(sourceStation)*fredMind.JudgementRatio(clock)*(c.MicroConditions?c.MicroConditions.VisibleCueRatio(felt.P,felt.Forward):1);
  float ahead=8,va=trajectory.SpeedAt(station-ahead),vb=trajectory.SpeedAt(station+ahead);float feed=(vb*vb-va*va)/(4*ahead);
  if(speed<target-1)feed=Mathf.Max(0,feed);
  bool physicalSafety=fredMind==null&&(adaptive!=null&&adaptive.EnabledForControl||lineLearner!=null&&lineLearner.Enabled)&&speed>AdaptiveCornerSession.SafeCeiling(s,trajectory,vehicle,station,effective,Profile.IsIdealProfile?1:F(.80+.18*Profile.Skill))+.5f;
  bool guard=fredMind!=null?(Mathf.Abs(lateral)>3||Mathf.Abs(felt.Beta)>.65f||c.StreamingBrake||c.Damage>.001f):(physicalSafety||Mathf.Abs(lateral)>1.5f||Mathf.Abs(beta)>.15f||rear>.15f||!c.Grounded||c.StreamingBrake||c.Damage>.001f);
  float ordinaryTarget=target,ordinaryFeed=feed;
  bool scheduled=adaptive!=null&&adaptive.Plan(s,trajectory,vehicle,station,speed,effective,brakeGain,F(Profile.PerceptionDelaySeconds),Profile.IsIdealProfile?1:F(.80+.18*Profile.Skill),guard,ref target,ref feed);
  if(guard)target=Mathf.Min(target,Mathf.Max(6,speed*.90f));
  if(physicalSafety)target=Mathf.Min(target,AdaptiveCornerSession.SafeCeiling(s,trajectory,vehicle,station,effective,Profile.IsIdealProfile?1:F(.80+.18*Profile.Skill)));
  float grade=Vector3.Dot(Physics.gravity,(trajectory.PointAt(station+3)-trajectory.PointAt(station-3)).normalized);
  float drag=vehicle.AeroForceCoefficient*speed*speed/c.Body.mass+vehicle.LinearDampingPerSecond*speed;
  var tractionLimit=c.PhysicalModelActive?OrdinaryTractionRequest.Evaluate(felt.Traction,vehicle.DriveForceNewtons(speed)):default(OrdinaryTractionLimit);
  float throttleCeiling=fredMind!=null?1:c.PhysicalModelActive?F(tractionLimit.ThrottleCeiling):1;
  float brake,throttle,ordinaryBrake,ordinaryThrottle;
  Longitudinal(ordinaryTarget,ordinaryFeed,speed,cap,grade,drag,felt.Lat,wantedLat,c.Body.mass,F(observed.LocalTractionDemandScale),out ordinaryBrake,out ordinaryThrottle);
  ordinaryThrottle=Mathf.Min(throttleCeiling,ordinaryThrottle);
  float ordinarySlewed=ordinaryBrake>.001f?0:Mathf.Min(throttleCeiling,Mathf.MoveTowards(previousThrottle,ordinaryThrottle,dt*(c.Engineering?.DrivingStyle==EngineerDrivingStyle.SmoothInputs?3:5)));
  Longitudinal(target,feed,speed,cap,grade,drag,felt.Lat,wantedLat,c.Body.mass,F(observed.LocalTractionDemandScale),out brake,out throttle);
  throttle=Mathf.Min(throttleCeiling,throttle);
  if(!IsInstructorReference&&!RetainedCalibrationFrozen&&s.Input.Brake>.15f&&felt.Long<-.5f&&Mathf.Abs(felt.Lat)<3)brakeGain=Mathf.Lerp(brakeGain,Mathf.Clamp(-felt.Long/s.Input.Brake,8,30),dt/(2+dt));
  adaptive?.Pedals(clock,station,dt,guard,ref brake,ref throttle,scheduled);
  if(fredMind!=null)
  {
   var recoveryPosition=perceived;
   float recoveryBeta=feel.Beta;
   var velocityDirection=feel.V.sqrMagnitude>1?feel.V.normalized:feel.Forward;
   float rejoinSource=r.Closest(recoveryPosition,out _,out _);
   var centreDelta=Flat(recoveryPosition-r.At(rejoinSource));
   float centreError=Vector3.Dot(centreDelta,Vector3.Cross(Vector3.up,r.PlanarForward(rejoinSource)));
   // Regain the middle of the supported track before blending to an edge/apex line.
   var centreTarget=r.At(rejoinSource+FredRecoveryCoordinator.Lookahead(speed));
   var racingTarget=trajectory.PointAt(station+FredRecoveryCoordinator.Lookahead(speed));
   var recoveryTarget=Vector3.Lerp(centreTarget,racingTarget,fredRecovery.RacingBlend);
   var targetDelta=Flat(recoveryTarget-recoveryPosition);
   float bearing=Vector3.SignedAngle(velocityDirection,targetDelta.normalized,Vector3.up)*Mathf.Deg2Rad;
   var sportingLimits=CircuitTrackLimits.Observe(r,c);
   bool outside=sportingLimits.Known&&sportingLimits.AllFourOutside;
   bool supported=DrivingCorridorAllowance.Support(route,recoveryPosition,out _)&&!outside;
   // A legal racing line may be several metres away from the target. Let the
   // ordinary controller correct it without a low-speed rejoin intervention.
   float departureError=outside?lateral:0;
   float recoveryCapacity=effective*9.81f;
   if(!c.RoadSurface)recoveryCapacity=Mathf.Min(recoveryCapacity,4.9f);
   int groundedFeel=0;foreach(bool contact in feel.Contacts)if(contact)groundedFeel++;
   float corrected=fredRecovery.Step(dt,supported,departureError,recoveryBeta,feel.Yaw,speed*trajectory.CurvatureAt(station),speed,bearing,targetDelta.magnitude,wheelbase,steerLimit,previousSteer*steerLimit,feel.Rear,ref throttle,ref brake,centreError,recoveryCapacity,groundedFeel);
   previousSteer=Mathf.Clamp(corrected/Mathf.Max(.01f,steerLimit),-1,1);
   if(c.StreamingBrake)throttle=0;
   if(!fredRecovery.StoppingSpin&&!DeveloperTrackRun.RecoveryProofRequested&&gripCheck.Apply(s,r,sourceStation,dt,ref throttle,ref brake))target=gripCheck.TargetMps;
   float drivenSlip=F(Math.Max(feel.Traction.W0.PositiveSlip,feel.Traction.W2.PositiveSlip));
   throttle*=1-.2f*steeringLoad.Warning;
   fredPedals.Apply(dt,drivenSlip,feel.Contacts[0]&&feel.Contacts[2],feel.BrakingAtLimit,!c.PhysicalABSFactoryEnabled,ref throttle,ref brake);
   throttleCeiling=Mathf.Min(throttleCeiling,fredPedals.PowerCeiling);
   if(fredRecovery.StoppingSpin){target=0;throttle=0;}
  }
  if(brake>.001f)previousThrottle=0;else previousThrottle=Mathf.Min(throttleCeiling,Mathf.MoveTowards(previousThrottle,throttle,dt*(c.Engineering?.DrivingStyle==EngineerDrivingStyle.SmoothInputs?3:5)));
  // This is the ordinary automatic-pedal service-brake gesture, not drive power.
  float powerPedal=fredMind!=null&&fredRecovery.StoppingSpin?FredRecoveryCoordinator.StopPowerPedal(brake):previousThrottle;
  adaptive?.ReceiptForFinal(target,brake,powerPedal,ordinaryBrake,ordinarySlewed);
  return new SilverstoneComparisonCommand{Steer=previousSteer,Throttle=powerPedal,Brake=brake,Handbrake=0,TargetMps=target,Diagnostic=new JObject{["pedalFeedback"]=fredMind!=null?fredPedals.Export():null,["tyreWeatherContext"]=fredMind?.PaceContext,["fredRecovery"]=fredMind!=null?fredRecovery.Export():null,["steeringAudit"]=steeringAudit,["steeringFeel"]=fredMind!=null?steeringLoad.Export():null,["lateralControlRecipe"]=fredMind!=null?FredSteeringControl.Recipe:"legacy-mpc",["controller"]="RacingDriverV2 predictive response",["adaptiveStrategy"]=adaptive?.Diagnostic(),["skill"]=Profile.Skill,["naturalAbility"]=Profile.NaturalAbility,["idealProfile"]=Profile.IsIdealProfile,["perceptionDelaySeconds"]=Profile.PerceptionDelaySeconds,["sourceStation"]=sourceStation,["lineStation"]=station,["lineErrorMetres"]=lateral,["separation"]=separation,["sideslipRadians"]=beta,["rearSyntheticExcess"]=rear,["learnedGrip"]=observed.EffectiveGrip,["gripContext"]=observed.SurfaceContext,["gripResponse"]=observed.Reason,["gripConfidence"]=observed.Confidence,["estimatedLateralUtilization"]=wantedLat/Mathf.Max(.1f,cap),["targetMps"]=target,["yawResponseGain"]=yawGain,["brakeGain"]=brakeGain,["envelopeFeedforwardAcceleration"]=feed,["measuredLateralAcceleration"]=lat,["sensedAgeSeconds"]=clock-felt.Time,["mpcCost"]=bestCost,["tractionRecipe"]=OrdinaryTractionRequest.Version,["tractionThrottleCeiling"]=throttleCeiling,["tractionReserveN"]=tractionLimit.RearForceReserveN,["tractionPositivePoweredSlip"]=tractionLimit.PositivePoweredSlip,["tractionObservationKnown"]=tractionLimit.Known,["tractionReason"]=c.PhysicalModelActive?tractionLimit.Reason:"Legacy ordinary observer ceiling",["guardReasons"]=new JObject{["physicalCeiling"]=physicalSafety,["line"]=Mathf.Abs(lateral)>1.5f,["bodySideslip"]=Mathf.Abs(beta)>.15f,["rearPoweredSlip"]=rear>.15f,["unsupported"]=!c.Grounded,["streaming"]=c.StreamingBrake,["damage"]=c.Damage>.001f}}};
 }
 static bool BrakingLimit(VehicleController car)
 {
  int count=0;foreach(bool active in car.PhysicalABSIntervening)if(active)count++;
  // F3 has no ABS. Sustained wheel-speed evidence under braking is still
  // observable to the driver; the caller also requires settled paved contacts.
  if(Core.Formula3Reference.IsModel(car.Metrics.Model))
   return car.PhysicalLongitudinalSlip[1]<-.15f||car.PhysicalLongitudinalSlip[3]<-.15f;
  return count>=2;
 }
 static TractionWheelObservation TractionWheel(VehicleController c,int i)=>new TractionWheelObservation(c.WheelGrounded[i],c.PhysicalNormalLoad[i],c.PhysicalTyreMu[i],c.PhysicalLateralForce[i],c.PhysicalLongitudinalSlip[i]);
 void Longitudinal(float target,float feed,float speed,float cap,float grade,float drag,float lateral,float wantedLat,float mass,float traction,out float brake,out float throttle) {
  float desired=Mathf.Clamp(feed+1.5f*(target-speed),-cap*.96f,cap*.8f),needed=desired-grade+drag;brake=0;throttle=0;
  if(needed<-.2f)brake=Mathf.Clamp01(-needed/Mathf.Max(8,brakeGain));
  else {float lateralUse=Mathf.Max(Mathf.Abs(lateral),wantedLat),reserve=Mathf.Sqrt(Mathf.Max(0,cap*cap-lateralUse*lateralUse))*.5f;float force=Mathf.Min(Mathf.Max(0,needed*mass),reserve*mass);throttle=Mathf.Clamp01(force/Mathf.Max(1,vehicle.DriveForceNewtons(speed)))*traction;}
 }
 float FeedbackSteering(float station,Vector3 p,float yaw,float beta,float rate,float speed,float wb) {
  var tangent=trajectory.Forward(station);float heading=WrapAngle(yaw-Mathf.Atan2(tangent.x,tangent.z));var right=Vector3.Cross(Vector3.up,tangent);float e=Vector3.Dot(p-trajectory.PointAt(station),right);
  float k=trajectory.CurvatureAt(station+speed*.14f);float ff=Mathf.Atan(wb*k/Mathf.Max(.5f,yawGain));
  if(fredMind!=null)return FredSteeringControl.Calculate(wb,speed,k,heading,beta,e,rate,F(Profile.PerceptionDelaySeconds),F(Profile.ControlTimeConstant)+(lastEngineerStyle==EngineerDrivingStyle.SmoothInputs ? .03f : 0),yawGain);
  return ff-F(Profile.FeedbackGain)*(heading+Mathf.Atan2(1.8f*e,Mathf.Max(5,speed)))+.10f*beta-.06f*(rate-speed*k);
 }
 float PredictCost(float station,Vector3 p,float yaw,float beta,float rate,float steering,float speed,float wb,float capacity,float bias,float initial,float limit) {
  float h=.10f,cost=0,input=previousSteer;int steps=Mathf.CeilToInt(F(Profile.PreviewSeconds)/h);
  for(int i=0;i<steps;i++) {
   float cmd=Mathf.Clamp(FeedbackSteering(station,p,yaw,beta,rate,speed,wb)+bias,-limit,limit);
   float a=Profile.IsIdealProfile?1:h/(F(Profile.ControlTimeConstant)+h);input=Mathf.Lerp(input,cmd/Mathf.Max(.01f,limit),a);
   steering=Mathf.MoveTowards(steering,input*limit,vehicle.SteeringRateRadiansPerSecond*h);
   float targetYaw=Mathf.Clamp(yawGain*speed*Mathf.Tan(steering)/wb,-capacity/Mathf.Max(3,speed),capacity/Mathf.Max(3,speed));rate=Mathf.Lerp(rate,targetYaw,h/(.16f+h));yaw+=rate*h;beta*=Mathf.Exp(-h*7);
   p+=new Vector3(Mathf.Sin(yaw+beta),0,Mathf.Cos(yaw+beta))*speed*h;station+=speed*h;
   var t=trajectory.Forward(station);float heading=WrapAngle(yaw-Mathf.Atan2(t.x,t.z));float e=Vector3.Dot(p-trajectory.PointAt(station),Vector3.Cross(Vector3.up,t));
   cost+=(2*e*e+10*heading*heading+.04f*(cmd-steering)*(cmd-steering))*h;
  }
  return cost+.01f*bias*bias;
 }
 public Vector3 InitialPositionAtSource(float sourceStation) {
  float d=Mathf.Repeat(sourceStation,route.Length);int n=trajectory.Points.Length,i=Mathf.Min(n-1,Mathf.FloorToInt(d/(route.Length/n)));int j=(i+1)%n;
  float next=j==0?route.Length:trajectory.SourceStations[j];float f=(d-trajectory.SourceStations[i])/Mathf.Max(.001f,next-trajectory.SourceStations[i]);
  var p=Vector3.Lerp(trajectory.Points[i],trajectory.Points[j],f);if(!DrivingCorridorAllowance.Support(route,p,out float y))throw new InvalidOperationException("Initial V2 path outside supported driving corridor");p.y=y;return p;
 }
 public Quaternion InitialRotationAtSource(float sourceStation) {var a=InitialPositionAtSource(sourceStation-2);var b=InitialPositionAtSource(sourceStation+2);return Quaternion.LookRotation(b-a,Vector3.up);}
 public JObject ExportLineProof() {var points=new JArray();foreach(var p in trajectory.Points)points.Add(new JArray(p.x,p.y,p.z));return new JObject{["controller"]="RacingDriverV2",["lengthMetres"]=trajectory.Length,["sourceCentreLineLengthMetres"]=route.Length,["samples"]=points,["profile"]=JObject.FromObject(Profile.Snapshot()),["trajectoryProof"]=trajectory.Proof.DeepClone(),["membership"]="Mode-specific street-body or supported circuit-tyre corridor; exact four-tyre sporting observations and physical guards remain authoritative"};}
 JObject Knowledge()=>new JObject{["kind"]="RacingDriverV2/knowledge",["driverRole"]=Role.ToString(),["schemaVersion"]=1,["routeFingerprint"]=Fingerprint(route),["completedLearningLaps"]=completedLaps,["speedUseMultiplier"]=speedUseMultiplier,["traceBriefState"]=traceBriefState==null?null:traceBriefState.DeepClone(),["experientialDriverV1"]=fredMind?.Export(),["cornerLearningV1"]=adaptive?.Export(),["circuitLineLearningV1"]=lineLearner?.Export(),["profile"]=JObject.FromObject(Profile.Snapshot()),["gripMemory"]=JObject.FromObject(grip.ExportState()),["yawResponseGain"]=yawGain,["brakeGain"]=brakeGain,["events"]=events.DeepClone(),["scope"]="Persistent knowledge; transient perception/control buffers reset at new physical session. Legacy Stig data retained separately, not coerced into new policy."};
 public JObject ExportCheckpoint() {var state=(JObject)Canonical(Knowledge());state["sha256"]=KnowledgeDigest(state);return state;}
 static JToken Canonical(JToken value) {
  if(value is JObject o){var r=new JObject();var keys=new List<string>();foreach(var p in o.Properties())keys.Add(p.Name);keys.Sort(StringComparer.Ordinal);foreach(var k in keys)r[k]=Canonical(o[k]);return r;}
  if(value is JArray a){var r=new JArray();foreach(var x in a)r.Add(Canonical(x));return r;}
  if(value.Type==JTokenType.Float)return new JValue(Convert.ToDouble(((JValue)value).Value,CultureInfo.InvariantCulture));return value.DeepClone();
 }
 static string KnowledgeDigest(JObject value){var c=(JObject)Canonical(value);c.Remove("sha256");using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(c.ToString(Newtonsoft.Json.Formatting.None)))).Replace("-","").ToLowerInvariant();}
 public void RestoreCheckpoint(GameSession s,RoutePath r,JObject value) {
  if(value==null||(string)value["sha256"]!=KnowledgeDigest(value))throw new ArgumentException("V2 knowledge checksum failed");
  if((string)value["kind"]!="RacingDriverV2/knowledge"||(int?)value["schemaVersion"]!=1||(string)value["routeFingerprint"]!=Fingerprint(r))throw new ArgumentException("Incompatible V2 knowledge source/schema");
  if(value["experientialDriverV1"] is JObject experiential)
  {
   if(fredMind==null||IsInstructorReference)throw new ArgumentException("Fred knowledge requires its named experiential driver");
   fredMind=FredDriverMind.Restore(experiential);Profile=fredMind.Response;
  }
  else if(fredMind!=null)throw new ArgumentException("Fred cannot import another driver's legacy checkpoint");
  if(Math.Abs((double)value["profile"]["Skill"]-Profile.Skill)>1e-8||Math.Abs((double)value["profile"]["NaturalAbility"]-Profile.NaturalAbility)>1e-8)throw new ArgumentException("Explicit profile migration required");
  if(((string)value["driverRole"]??"Learner")!=Role.ToString())throw new ArgumentException("Explicit driver role migration required");
  if(IsInstructorReference&&((int?)value["completedLearningLaps"]!=0||(float)value["yawResponseGain"]!=1||(float)value["brakeGain"]!=24))throw new ArgumentException("Fixed instructor calibration cannot be learned");
  var memory=value["gripMemory"].ToObject<GripObserverState>();var check=new RacingGripObserverV2();check.RestoreState(memory);float yg=(float)value["yawResponseGain"],bg=(float)value["brakeGain"];int count=(int)value["completedLearningLaps"];if(!(!float.IsNaN(yg)&&!float.IsInfinity(yg))||yg<.4f||yg>1.6f||!(!float.IsNaN(bg)&&!float.IsInfinity(bg))||bg<8||bg>30||count<0)throw new ArgumentException("Invalid V2 learned capability");
  float restoredUse=(float?)value["speedUseMultiplier"]??1;if(float.IsNaN(restoredUse)||float.IsInfinity(restoredUse)||restoredUse<.94f||restoredUse>1)throw new ArgumentException("Invalid V2 speed use");
  if(IsInstructorReference&&(restoredUse!=1||memory.LastContext!=null||memory.Contexts.Count!=0||value["traceBriefState"] is JObject))throw new ArgumentException("Fixed instructor cannot restore learned strategy/grip history");
  AdaptiveCornerSession restoredAdaptive=null;if(value["cornerLearningV1"] is JObject savedExtension){if(IsInstructorReference)throw new ArgumentException("Instructor cannot restore corner learning");restoredAdaptive=new AdaptiveCornerSession(JObject.FromObject(Profile.Snapshot()).ToString(Newtonsoft.Json.Formatting.None),(JObject)savedExtension.DeepClone());}
  CircuitLineLearner restoredLines=null;
  if(value["circuitLineLearningV1"] is JObject savedLines)
  {
   if(IsInstructorReference)throw new ArgumentException("Instructor cannot restore line learning");
   restoredLines=new CircuitLineLearner(savedLines,fredMind!=null);
  }
  lineLearner=restoredLines;
  grip.RestoreState(memory);
  observed=null;if(memory.LastContext!=null)foreach(var c in memory.Contexts)if(c.SurfaceContext==memory.LastContext)observed=new GripObserverSnapshot{SurfaceContext=c.SurfaceContext,EstimatedGrip=c.EstimatedGrip,EffectiveGrip=c.EstimatedGrip*Mathf.Max(.0001f,s.Car.TyreFactor),Confidence=c.Confidence,LocalTractionDemandScale=1,Reason="RestoredKnowledge"};
  adaptive=restoredAdaptive;
  speedUseMultiplier=restoredUse;traceBriefState=value["traceBriefState"] as JObject;traceBriefState=traceBriefState==null?null:(JObject)traceBriefState.DeepClone();
  yawGain=yg;brakeGain=bg;completedLaps=count;events.Clear();foreach(var e in (JArray)value["events"])events.Add(e.DeepClone());BeginLap(s,r,true,count);
 }
 public JObject ConsiderTraceBrief(JObject brief) {
  if(brief==null)throw new ArgumentNullException(nameof(brief));
  if(IsInstructorReference)return new JObject{["action"]="defer",["proposalAllowed"]=false,["reason"]="Fixed instructor never learns from briefings",["profileUnchanged"]=true,["physicalLimitsUnchanged"]=true};
  var proposal=brief["proposal"] as JObject;float previous=speedUseMultiplier;
  double suggested;bool bounded=RacingDriverV2Briefing.TryGetBoundedProposal(brief,previous,out suggested);bool allowed=learning&&bounded;
  string action=(string)proposal?["action"]??"defer";
  if(RetainedCalibrationFrozen)allowed=false;
  if(allowed)speedUseMultiplier=(float)suggested;
  traceBriefState=(JObject)brief.DeepClone();
  var response=new JObject{["event"]="traceBriefConsidered",["action"]=action,["proposalAllowed"]=allowed,["previousSpeedUseMultiplier"]=previous,["nextSpeedUseMultiplier"]=speedUseMultiplier,["reason"]=allowed?(string)proposal?["reason"]:"Deferred or refused by bounded proposal validation",["profileUnchanged"]=true,["physicalLimitsUnchanged"]=true,["scope"]="Bounded conservative driving-policy experiment; feedback cannot increase rating, grip, force or corridor."};events.Add(response.DeepClone());return response;
 }
 public void EndLap(JObject report) {report["skillBeforeLearning"]=Profile.Skill;report["tyreWeatherTransitionDuringLap"]=environmentTransitionDuringLap;if(fredMind!=null)report["tyreWeatherAwareness"]=fredMind.ConditionsSummary.DeepClone();if(lineLearner!=null&&learning)report["cornerStrategyLearning"]=lineLearner.End(report);if(fredMind!=null&&learning){fredMind.CompletePassages(report["cornerStrategyLearning"] as JObject,(bool?)report["valid"]==true);Profile=fredMind.Response;report["experientialDriver"]=fredMind.Export();}if(adaptive!=null&&learning)report["cornerLearning"]=adaptive.End(report);if(learning&&(bool?)report["valid"]==true)completedLaps++;report["skillAfterLearning"]=Profile.Skill;report["speedUseMultiplier"]=speedUseMultiplier;report["stigController"]=new JObject{["controller"]="RacingDriverV2",["driverRole"]=Role.ToString(),["profile"]=JObject.FromObject(Profile.Snapshot()),["learning"]=learning,["samples"]=samples,["maximumLineErrorMetres"]=maximumError,["completedLearningLaps"]=completedLaps,["gripObserver"]=observed==null?null:JObject.FromObject(observed),["yawResponseGain"]=yawGain,["brakeGain"]=brakeGain,["retainedCalibrationFrozen"]=RetainedCalibrationFrozen,["scope"]="Profile ratings are initial tuning, not proof of perfect human replication or optimal car control."};}
 public static string Fingerprint(RoutePath r) {using(var sha=SHA256.Create()){var bytes=new List<byte>(Encoding.UTF8.GetBytes("RacingSourceGeometryV2"));for(int i=0;i<r.Points.Length;i++){var p=r.Points[i];float station=r.DistanceAtPoint(i);bytes.AddRange(BitConverter.GetBytes(p.x));bytes.AddRange(BitConverter.GetBytes(p.y));bytes.AddRange(BitConverter.GetBytes(p.z));bytes.AddRange(BitConverter.GetBytes(r.Width(station)));bytes.AddRange(BitConverter.GetBytes(r.At(station).y));}return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-","").ToLowerInvariant();}}
}
}
