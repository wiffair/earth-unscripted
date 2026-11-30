using System;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted {
 public sealed class RoadOvertaking {
  readonly GameSession owner;readonly DeveloperRoadPlan plan;readonly DeveloperRoadRequest request;
  readonly RoadOvertakeManoeuvre manoeuvre=new RoadOvertakeManoeuvre();readonly RaycastHit[] sightHits=new RaycastHit[32];readonly RaycastHit[] supportHits=new RaycastHit[32];readonly Collider[] staticHits=new Collider[64];readonly Vector3[] wheelFootprint=new Vector3[4];Bounds staticEnvelope;
  double next,lastEstimate;float admittedEnd;string sourceWay;int passingOrdinal,passingDirection;float side;RoadOvertakeObservation observation;
  public int Revision{get;private set;}
  public bool Active=>manoeuvre.Active;public int Indicator=>manoeuvre.Indicator;public float TargetCap=>manoeuvre.TargetCap;
  public JObject Diagnostic=>manoeuvre.Diagnostic;
  public RoadOvertaking(GameSession session,DeveloperRoadPlan route,DeveloperRoadRequest choices){owner=session;plan=route;request=choices;}
  public void Interrupt(StigRoadDriverV2 driver,string reason,bool failure=true){manoeuvre.Bind(driver.OvertakingKnowledge,request.learning);manoeuvre.Interrupt(Time.realtimeSinceStartupAsDouble,reason,failure);if(manoeuvre.KnowledgeChanged)driver.SaveFredMind(owner);}
  static float Extent(Bounds bounds,Vector3 axis)=>RoadOvertakeDecision.PhysicalExtent(bounds,axis);
  string Key(GeoRoad road)=>string.IsNullOrEmpty(road.NativeSourceWay)?road.id:road.NativeSourceWay;
  bool Point(float station,out Vector3 point,out GeoRoad road){
   point=default;var region=owner.World.AutomaticWorld.Region;var projection=region.ProjectRoutePlanXZ(plan.Guide.At(station),plan.Guide.SourcePlanarForward(station));road=projection.Road;
   if(road==null||Key(road)!=sourceWay||!LaneProfile.Has(road)||road.NativeLaneDirections==null||road.NativeLaneThroughMap==null)return false;
   var section=LaneProfile.At(road,projection.SourceDistance);int found=-1;
   for(int i=0;i<section.Lanes&&i<road.NativeLaneDirections.Length&&i<road.NativeLaneThroughMap.Length;i++)if(road.NativeLaneDirections[i]==passingDirection&&road.NativeLaneThroughMap[i]==passingOrdinal&&section.Edge(i+1)-section.Edge(i)>=Mathf.Max(owner.Car.Metrics.ColliderWidth,owner.Car.Metrics.MirrorSpan)+.6f){found=i;break;}
   if(found<0)return false;region.RoadPoint(road,projection.SourceDistance,out var forward);point=projection.Point+Vector3.Cross(Vector3.up,forward).normalized*(section.Edge(found)+section.Edge(found+1))*.5f;point.y=region.RoadSurfaceHeightForRoad(road,point.x,point.z);return true;
  }
  public bool Apply(float station,ref Vector3 point){float blend=manoeuvre.BlendAt(station);if(blend<=0)return true;if(!Point(station,out var candidate,out _))return false;point=Vector3.Lerp(point,candidate,blend);return true;}
  bool SelectLane(float station,out GeoRoad road,out bool opposing,out string reason){
   opposing=false;reason="A complete source lane profile is required";var region=owner.World.AutomaticWorld.Region;var p=region.ProjectRoutePlanXZ(plan.Guide.At(station),plan.Guide.SourcePlanarForward(station));road=p.Road;
   if(road==null||!LaneProfile.Has(road)||road.NativeLaneDirections==null||road.NativeLaneThroughMap==null||road.roundabout||road.tunnel)return false;
   region.RoadPoint(road,p.SourceDistance,out var forward);int direction=Vector3.Dot(forward,plan.Guide.PlanarForward(station))>=0?1:-1;var section=LaneProfile.At(road,p.SourceDistance);
   float home=LaneProfile.LaneCentre(road,p.SourceDistance,direction,region.drivingSide);int index=-1;
   for(int i=0;i<section.Lanes;i++)if(Mathf.Abs((section.Edge(i)+section.Edge(i+1))*.5f-home)<.1f){index=i;break;}
   side=-Mathf.Sign(region.drivingSide);int candidate=index+(int)(side*direction);
   if(index<0||candidate<0||candidate>=section.Lanes||candidate>=road.NativeLaneDirections.Length||candidate>=road.NativeLaneThroughMap.Length){reason="No adjacent overtaking lane";return false;}
   int newDirection=road.NativeLaneDirections[candidate],newOrdinal=road.NativeLaneThroughMap[candidate];opposing=newDirection!=direction;
   if(newOrdinal<0||newDirection==0||section.Edge(candidate+1)-section.Edge(candidate)<Mathf.Max(owner.Car.Metrics.ColliderWidth,owner.Car.Metrics.MirrorSpan)+.6f){reason="Passing lane is narrow, shared or not a through lane";return false;}
   if(opposing&&road.oneWay!=0){reason="Opposing travel on a one-way road is forbidden";return false;}
   // Older cache profiles do not carry solid-line/overtaking restrictions.
   // Never invent permission when compliance is enabled. The explicit rules-off
   // option permits considering the lane, while all physical checks remain.
   if(opposing&&request.obeyRoadMarkings){reason="Opposing-lane marking permission is unavailable";return false;}
   string key=Key(road);if(manoeuvre.Active&&(sourceWay!=key||passingOrdinal!=newOrdinal||passingDirection!=newDirection)){reason="Passing road binding changed";return false;}sourceWay=key;passingOrdinal=newOrdinal;passingDirection=newDirection;reason=null;return true;
  }
  bool Sight(Vector3 point){var car=owner.Car;var forward=plan.Guide.PlanarForward(observation.Station);var right=Vector3.Cross(Vector3.up,forward);var eye=car.Body.position+Vector3.up*1.25f+right*(side*.35f);var delta=point+Vector3.up*1.25f-eye;
   int count=Physics.RaycastNonAlloc(eye,delta.normalized,sightHits,delta.magnitude,~0,QueryTriggerInteraction.Ignore);if(count==sightHits.Length)return false;
   for(int i=0;i<count;i++){var c=sightHits[i].collider;if(c&&c.attachedRigidbody!=car.Body&&sightHits[i].distance<delta.magnitude-.5f)return false;}return true;
  }
  bool Relevant(RoadOvertakeActor actor,float station,Vector3 forward){
   var delta=actor.Bounds.center-owner.Car.Body.position;float along=Vector3.Dot(delta,forward);if(Mathf.Abs(along)>800)return false;float at=Mathf.Clamp(station+along,0,plan.Guide.Length-1);var region=owner.World.AutomaticWorld.Region;var p=region.ProjectRoutePlanXZ(plan.Guide.At(at),plan.Guide.SourcePlanarForward(at));if(p.Road==null)return true;float ground=region.RoadSurfaceHeightForRoad(p.Road,actor.Bounds.center.x,actor.Bounds.center.z);return actor.Bounds.min.y<=ground+3&&actor.Bounds.max.y>=ground-.5f;
  }
  void Decide(StigRoadDriverV2 driver,RoadOvertakeObservation o,double now){manoeuvre.Tick(o,now);if(manoeuvre.KnowledgeChanged)driver.SaveFredMind(owner);}
  public void Update(StigRoadDriverV2 driver,float station){
   if(request.driverName!="Fred"||request.instructor||driver.OvertakingKnowledge==null)return;
   double now=Time.realtimeSinceStartupAsDouble;if(now<next)return;next=now+.2;Revision++;
   manoeuvre.Bind(driver.OvertakingKnowledge,request.learning);var car=owner.Car;var region=owner.World.AutomaticWorld.Region;var forward=plan.Guide.PlanarForward(station);var right=Vector3.Cross(Vector3.up,forward);
   observation=new RoadOvertakeObservation{Station=station,Speed=car.AbsoluteSpeed,Side=-Mathf.Sign(region.drivingSide),Refusal="No slower vehicle to pass"};var o=observation;
   if(!driver.TrafficSafety.TryOvertakingActors(owner,out var actors,out var egoBounds,out var egoLocal,out var reason)){o.Refusal=reason;Decide(driver,o,now);return;}
   o.Fresh=!car.StreamingBrake&&!owner.PreparingStart;
   if(!plan.TryUnlearnedLane(station,out var home)){o.Refusal="Home lane unavailable";Decide(driver,o,now);return;}
   o.HomeError=Vector3.ProjectOnPlane(car.Body.position-home,Vector3.up).magnitude;o.EgoLength=Extent(egoBounds,forward)*2;
   if(!manoeuvre.Active&&(o.HomeError>.8f||car.AbsoluteSpeed<3||car.Reverse||Vector3.Angle(car.transform.forward,forward)>12))o.Fresh=false;
   float homeLateral=Vector3.Dot(home-car.Body.position,right),best=float.PositiveInfinity;RoadOvertakeActor leader=default;bool haveLead=false;
   foreach(var actor in actors){var delta=actor.Bounds.center-car.Body.position;if(!Relevant(actor,station,forward))continue;float along=Vector3.Dot(delta,forward),lateral=Vector3.Dot(delta,right);bool tracked=manoeuvre.Active&&actor.Id==manoeuvre.Leader;
    if(tracked||!manoeuvre.Active&&along>8&&along<160&&Mathf.Abs(lateral-homeLateral)<Extent(actor.Bounds,right)+car.Metrics.ColliderWidth*.5f&&Vector3.Dot(actor.Velocity,forward)>=0&&along<best){leader=actor;best=along;haveLead=true;if(tracked)break;}}
   o.LeadPresent=haveLead;o.Leader=haveLead?leader.Id:null;
   if(!haveLead&&!manoeuvre.Active){Decide(driver,o,now);return;}
   if(!SelectLane(station,out var road,out bool opposing,out reason)){
    // Keep the admitted passing lane binding during a manoeuvre; a changed road
    // publication is a hold, never an instruction to jump back into traffic.
    o.Refusal=reason;Decide(driver,o,now);return;
   }
   o.Side=side;o.RoadType=opposing?"single-lane-two-way":road.kind=="motorway"?"motorway":"dual-or-multilane";o.Rules=true;
   o.LeadRelative=haveLead?Vector3.Dot(leader.Bounds.center-car.Body.position,forward):0;o.LeadSpeed=haveLead?Mathf.Max(0,Vector3.Dot(leader.Velocity,forward)):0;o.LeadLength=haveLead?Extent(leader.Bounds,forward)*2:5;
   o.Gap=Mathf.Max(0,o.LeadRelative-(o.EgoLength+o.LeadLength)*.5f);
   float nominal=plan.PreviewTarget(station);float visibility=Mathf.Clamp(2.5f/Mathf.Max(.0001f,owner.Conditions.Fog),35,600);
   if(owner.Conditions.Daylight<.3f){float beam=0;foreach(var light in car.GetComponentsInChildren<Light>())if(light&&light.enabled&&light.type==LightType.Spot)beam=Mathf.Max(beam,light.range);visibility=Mathf.Min(visibility,Mathf.Max(15,beam));}
   o.Desired=Mathf.Min(nominal,Mathf.Max(car.AbsoluteSpeed,o.LeadSpeed)+10);
   var cap=car.CapturePhysicalCapability();float force=(float)(car.PhysicalDriverGearForce(car.AbsoluteSpeed)-car.PhysicalDriverRollingForce-car.PhysicalDriverEngineLossForce-cap.AeroForceCoefficient*car.AbsoluteSpeed*car.AbsoluteSpeed);
   o.Acceleration=Mathf.Clamp(force/car.Body.mass*.6f,0,3);o.Expected=RoadOvertakeDecision.PassSeconds(o.Speed,o.LeadSpeed,o.Desired,o.Acceleration,o.Gap,o.EgoLength,o.LeadLength,driver.OvertakingKnowledge.ReserveFor(o.RoadType));
   bool feasible=!double.IsInfinity(o.Expected)&&!double.IsNaN(o.Expected)&&o.Expected<=(opposing?18:25);
   if(!feasible&&!manoeuvre.Active){o.Refusal="Insufficient speed advantage or acceleration for a short pass";Decide(driver,o,now);return;}
   if(!feasible){o.Expected=Math.Max(3,lastEstimate);o.PassClear=false;}else lastEstimate=o.Expected;
   float distance=manoeuvre.Active?Mathf.Clamp(admittedEnd-station,20,590):Mathf.Min(590,Mathf.Max(50,(float)(o.Desired*o.Expected+20)));if(!manoeuvre.Active)admittedEnd=station+distance;float known=Mathf.Min(visibility,owner.World.AutomaticWorld.SupportedAheadMetres);
   o.Visibility=known>=(opposing?(float)((o.Desired+Mathf.Max(27,o.Desired))*(o.Expected+3)+10):distance);
   o.Geometry=station+distance<plan.Guide.Length-20;o.PassClear=feasible;o.HomeClear=true;
   if(!Point(station,out var passing,out _))o.Geometry=false;else o.PassError=Vector3.ProjectOnPlane(car.Body.position-passing,Vector3.up).magnitude;
   float passLateral=Vector3.Dot(passing-car.Body.position,right),half=car.Metrics.ColliderWidth*.5f+.3f;
   foreach(var actor in actors){var delta=actor.Bounds.center-car.Body.position;if(!Relevant(actor,station,forward))continue;float along=Vector3.Dot(delta,forward),lateral=Vector3.Dot(delta,right),velocity=Vector3.Dot(actor.Velocity,forward),width=Extent(actor.Bounds,right)+half,length=Extent(actor.Bounds,forward)+o.EgoLength*.5f;
    if(Mathf.Abs(lateral-homeLateral)<width){if(actor.Id!=o.Leader&&along>o.LeadRelative&&along-o.LeadRelative-(o.LeadLength*.5f+Extent(actor.Bounds,forward))<o.EgoLength+2*Mathf.Max(10,o.Desired*1.5f))o.PassClear=false;if(along>=0&&along-length<Mathf.Max(10,o.Speed*1.5f))o.HomeClear=false;if(along<0&&!RoadOvertakeDecision.RearGapClear(-along-length,velocity,o.Speed))o.HomeClear=false;}
    if(actor.Id==o.Leader||Mathf.Abs(lateral-passLateral)>width)continue;
    if(velocity<0&&along>0&&!RoadOvertakeDecision.OncomingClear(along-length,o.Desired-velocity,o.Expected))o.PassClear=false;
    else if(along<0&&-along-length<Mathf.Max(12,Mathf.Max(0,velocity-o.Desired)*(float)(o.Expected+3)+o.Speed*1.5f))o.PassClear=false;
    else if(along>=0&&velocity>=0&&along-length<distance&&along-length+(velocity-o.Desired)*(float)o.Expected<Mathf.Max(10,o.Speed*1.5f))o.PassClear=false;
   }
   float roof=egoLocal.max.y+car.Body.position.y-car.RoadSupportHeight;staticEnvelope=new Bounds(new Vector3(egoLocal.center.x,(roof+.16f)*.5f,egoLocal.center.z),new Vector3(Mathf.Max(egoLocal.size.x,car.Metrics.MirrorSpan)+.2f,Mathf.Max(.2f,roof-.16f),egoLocal.size.z+.2f));
   for(int w=0;w<4;w++)wheelFootprint[w]=Quaternion.Inverse(car.Body.rotation)*(car.ContactPoints[w]-car.Body.position);
   int samples=Mathf.CeilToInt(distance/10);
   for(int i=0;i<=samples&&o.Geometry;i++){float at=station+distance*i/samples;
    if(!Point(at,out var point,out var source)||source.roundabout||source.tunnel||Vector3.Angle(forward,plan.Guide.PlanarForward(at))>12){o.Geometry=false;break;}
    float sourceAt=region.RoadProgress(source,point);if((region.RoadsAtJunction(source.start).Count>2&&sourceAt<30)||(region.RoadsAtJunction(source.end).Count>2&&source.length-sourceAt<30)){o.Geometry=false;break;}
    var facing=Quaternion.LookRotation(plan.Guide.PlanarForward(at));
    if(!RoadOvertakeClearance.Clear(point,facing,staticEnvelope,wheelFootprint,car.Body,supportHits,staticHits,out _)){o.Geometry=false;break;}
    if(plan.TryUnlearnedLane(at,out var raw)){
     float outbound=RoadOvertakeDecision.Blend(at,station,Mathf.Max(18,o.Speed*3));float inbound=1-RoadOvertakeDecision.Blend(at,station+distance-Mathf.Max(18,o.Desired*3),Mathf.Max(18,o.Desired*3));float blend=manoeuvre.Active?manoeuvre.BlendAt(at):Mathf.Min(outbound,inbound);var swept=Vector3.Lerp(raw,point,blend);
     if(!RoadOvertakeClearance.Clear(swept,facing,staticEnvelope,wheelFootprint,car.Body,supportHits,staticHits,out _)){o.Geometry=false;break;}
    }else{o.Geometry=false;break;}
    if(i>0&&!Sight(point))o.Visibility=false;
   }
   if(o.Geometry&&(!plan.TryUnlearnedLane(station+distance,out var returnPoint)||!RoadOvertakeClearance.Clear(returnPoint,Quaternion.LookRotation(plan.Guide.PlanarForward(station+distance)),staticEnvelope,wheelFootprint,car.Body,supportHits,staticHits,out _)))o.Geometry=false;
   o.Refusal=!o.Geometry?"No continuous wide supported passing and return corridor":!o.Visibility?"Insufficient clear view to finish and return":!o.PassClear?"Passing lane has rear, ahead or oncoming conflict":null;
   Decide(driver,o,now);
  }
 }
}
