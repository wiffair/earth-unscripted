using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Native = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted
{
    // Private, explicitly dispatched native QA. Never auto-installed in ordinary play.
    public sealed class Beta33RoadAcceptanceVerification : MonoBehaviour
    {
        public const string Flag="-earthUnscriptedBeta33RoadAcceptance";
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        const string LaneFlag="-earthUnscriptedBeta33LaneTransition";
        string laneMode;bool LaneMode=>laneMode!=null;
        readonly JObject report=new JObject { ["schema"]=1,["qualified"]=false,["manualVisualReviewRequired"]=true };
        readonly JArray history=new JArray(),queries=new JArray(),shoulders=new JArray(),barriers=new JArray();
        readonly List<string> errors=new List<string>();
        GameSession s; Native renderer;GeoRegion region;GeoRoad road;Native.Feature feature;Native.MappedBarrier barrier;
        string output;double deadline;float begin,end;int direction;bool inputSaved,inputEnabled,claimed;
        static JArray V(Vector3 v)=>new JArray(v.x,v.y,v.z);
        static void Check(bool okay,string why){if(!okay)throw new InvalidOperationException(why);}
        static string Arg(string key){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,key);return i<0?null:i+1<a.Length?a[i+1]:throw new ArgumentException("Missing "+key);}
        static bool Exact(string a,string b)=>a!=null&&b!=null&&Path.GetFullPath(a)==Path.GetFullPath(b);
        void Awake()
        {
            var a=Environment.GetCommandLineArgs();
            Check(Requested&&SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&!BenchmarkDrives.Active,"Explicit isolated native road acceptance required");
            Check(Guid.TryParseExact(Arg(Flag),"N",out var nonce)&&Arg("-earthUnscriptedBetaSmoke")==nonce.ToString("N"),"Road and fresh smoke nonce must match exactly");
            Check(!a.Any(x=>x=="-earthUnscriptedSharedProfile"||x==Beta33AcceptanceVerification.Flag||x=="-earthUnscriptedBenchmark"),"Shared profile or competing acceptance/benchmark owner refused");
            laneMode=Arg(LaneFlag);Check(laneMode==null||laneMode=="add"||laneMode=="drop","Lane transition mode must be add or drop");
            output=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+nonce.ToString("N"));
            Check(Exact(output,SinglePlayerBeta.VerificationOutput)&&Exact(SinglePlayerBeta.DataRoot,Path.Combine(output,"BetaData")),"Nonce output/data root mismatch");
            Check(Exact(PlayerProfile.StoragePath,Path.Combine(output,"BetaData","beta-save.json"))&&Exact(CareerStorage.Folder,Path.Combine(output,"BetaData","beta-save.json.careers")),"Nonce storage mismatch");
            using(var claim=new FileStream(Path.Combine(output,"beta33-road-claim"),FileMode.CreateNew,FileAccess.Write,FileShare.None))claim.WriteByte(1);
            claimed=true;deadline=Time.realtimeSinceStartupAsDouble+600;Application.logMessageReceived+=Log;
            report["graphics"]=GameGraphics.Name;report["version"]=Application.version;
            report["setupPolicy"]="One committed supported-rest initialization; production occupied/static clearance and streaming coverage retained; ordinary session.Input thereafter";
            report["history"]=history;report["selectionQueries"]=queries;report["shoulderSamples"]=shoulders;report["barrierSamples"]=barriers;
        }
        void Log(string message,string stack,LogType type){if((type==LogType.Error||type==LogType.Exception)&&errors.Count<12)errors.Add(message.Substring(0,Math.Min(1200,message.Length)));}
        void OnDestroy(){Application.logMessageReceived-=Log;if(s&&inputSaved)s.Input.enabled=inputEnabled;}
        void Guard(){Check(Time.realtimeSinceStartupAsDouble<=deadline,"Bounded native road acceptance deadline");Check(!File.Exists(Path.Combine(output,"cancel-beta33")),"Coordinator cancellation");}
        void Save(string stage){report["stage"]=stage;report["errors"]=new JArray(errors);File.WriteAllText(Path.Combine(output,"beta33-road-result.json"),report.ToString());}
        IEnumerator Start()
        {
            Exception failure=null;var work=new Stack<IEnumerator>();work.Push(Exercise());
            while(work.Count>0)
            {
                object item=null;bool more=false;
                try{Guard();more=work.Peek().MoveNext();if(more)item=work.Peek().Current;}catch(Exception e){failure=e;}
                if(failure!=null)break;if(!more){(work.Pop() as IDisposable)?.Dispose();continue;}
                if(item is IEnumerator child)work.Push(child);else yield return item;
            }
            while(work.Count>0)(work.Pop() as IDisposable)?.Dispose();
            if(s&&s.Input){s.Input.Throttle=0;s.Input.Brake=1;s.Input.Steer=0;if(inputSaved)s.Input.enabled=inputEnabled;}
            if(failure!=null)report["failurePreparationEvidence"]=BetaInitialPreparationEvidence.Capture(s,renderer);
            report["rawFunctionalPass"]=failure==null&&errors.Count==0;report["qualified"]=false;report["failure"]=failure?.ToString();
            report["notVerified"]=new JArray("Surveyed shoulder dimensions or mapped provenance for inferred barriers","Manual review of actual native road PNG","Other graphics pipeline requires separate nonce launch");
            if(LaneMode)report["notVerified"]=new JArray("Native PNGs require manual visual review; mesh and collider samples alone do not qualify visual acceptance","No island, stacked-level, bridge or successor traversal coverage is claimed by this ground-level fixture","Surveyed dimensions; inferred barrier provenance is not mapped ground truth","Other graphics pipeline requires a separate fresh nonce launch");
            if(claimed){Save(failure==null?"functional-complete-awaiting-visual-review":"failed");File.WriteAllText(Path.Combine(output,"result.json"),report.ToString());}
            // Captures occur inside Exercise before menu teardown. Failure never substitutes a menu image.
            if(s)s.SetMenu(true);Application.Quit(failure==null&&errors.Count==0?0:3);
        }
        IEnumerator Exercise()
        {
            Save("waiting-presentation");
            while(!(s=FindFirstObjectByType<GameSession>())||!s.BootReady||!s.DrivePresentationReady)
            {Guard();if(SinglePlayerBeta.StartupError!=null)throw new IOException(SinglePlayerBeta.StartupError);if(s&&s.BootFailed)throw new IOException(s.BootStatus);yield return null;}
            Check(s.World.AutomaticWorld&&s.World.AutomaticWorld.Ready&&!s.World.IsCircuit&&!s.Network.Active&&!s.Car.NetworkDriven&&!s.Car.Replica&&!FindFirstObjectByType<BetaSmokeVerification>()&&!FindFirstObjectByType<Beta33AcceptanceVerification>(),"Ordinary automatic free drive owner required");
            renderer=s.World.AutomaticWorld.Renderer;report["initialPreparationEvidence"]=BetaInitialPreparationEvidence.Capture(s,renderer);region=s.World.Route.Region;s.SetMenu(true);
            if(LaneMode){SelectLaneTransition();Save("selected-published-lane-fixture");ProbeLaneTransition();}
            else
            {
                Select();Save("selected-published-fixture");ProbeShoulders();ProbeBarrier();
                Check(shoulders.Count>=6&&shoulders.All(x=>(bool)x["pavedHit"]&&(bool)x["solidBoundaryMesh"]),"Paved shoulder or solid boundary/profile mesh evidence missing");
                Check(barriers.Any(x=>(bool)x["physicalHit"]),"No actual physical median barrier hit at ground +0.4 m");
            }
            var initial=Guide(begin,out var forward);float damage=s.Car.Damage;
            Check(s.Car.TryInitializeSupportedRest(initial,Quaternion.LookRotation(forward,Vector3.up),out var why,out var missing),"Initial legal lane placement refused: "+why+" missing="+missing);
            report["initialPlacement"]=new JObject{["committedCount"]=1,["hint"]=V(initial),["actual"]=V(s.Car.Body.position),["damage"]=damage};
            inputSaved=true;inputEnabled=s.Input.enabled;s.Input.enabled=false;s.Car.StartLocked=false;s.Input.Throttle=0;s.Input.Brake=1;s.Input.Steer=0;s.SetMenu(false);
            // Let real fixed-step contacts settle, retaining physical support checks throughout.
            var rest=s.Car.Body.position;double settle=Time.fixedTimeAsDouble+.24;int settleSamples=0;
            while(Time.fixedTimeAsDouble<settle)
            {
                yield return new WaitForFixedUpdate();Guard();settleSamples++;
                Check(!s.Menu&&!s.Car.NetworkDriven&&Mathf.Abs(s.Car.Damage-damage)<.001f&&Vector3.Distance(rest,s.Car.Body.position)<.25f&&s.Car.AbsoluteSpeed<.5f,"Stationary initial support settling moved/damaged vehicle");
                foreach(var contact in s.Car.ContactPoints)Check(Ground(contact,out _),"Initial settling lost physical wheel support");
            }
            Check(s.Car.WheelGrounded.All(x=>x)&&s.Car.ContactSurfaceNames.All(x=>x=="Road asphalt"),"Settled four-wheel asphalt contact unavailable");
            report["stationarySettle"]=new JObject{["simulationSeconds"]=.24f,["fixedSamples"]=settleSamples,["fourPhysicalRayChecksPerSample"]=true,["finalGroundedWheels"]=s.Car.WheelGrounded.Count(x=>x)};
            deadline=Time.realtimeSinceStartupAsDouble+60;float travelled=0;var prior=s.Car.Body.position;double began=Time.realtimeSinceStartupAsDouble,next=began;
            int samples=0;bool captured=false;float maximumSpeed=0;
            while(true)
            {
                yield return new WaitForFixedUpdate();Guard();var c=s.Car;var now=c.Body.position;float dt=Time.fixedDeltaTime;
                float delta=Vector3.Distance(now,prior);Check(delta<=Mathf.Max(1,dt*12),"Position discontinuity/jump");travelled+=delta;prior=now;
                Check(!c.NetworkDriven&&!s.Menu&&s.DrivePresentationReady,"Ordinary driving presentation/input ownership lost");
                Check(c.WheelGrounded.All(x=>x)&&c.ContactSurfaceNames.All(x=>x=="Road asphalt"),"Four-wheel asphalt support lost");
                Check(Mathf.Abs(c.Damage-damage)<.001f&&Mathf.Abs(c.Body.linearVelocity.y)<3,"Damage or airborne/vertical excursion");
                maximumSpeed=Mathf.Max(maximumSpeed,c.AbsoluteSpeed);Check(c.AbsoluteSpeed*DrivingMath.MphPerMetreSecond<=20.1f,"20 mph traversal ceiling exceeded");
                float at=region.RoadProgress(road,now),remaining=(end-at)*direction;
                if(LaneMode){var projection=region.ProjectRoadForVehicle(now,c.RoadSupportHeight);Check(projection.OnRoad&&projection.Road.NativeSourceWay==road.NativeSourceWay&&projection.Road.layer==road.layer,"Traversal vehicle projection changed source or physical level");Check(SourceAt(at)<feature.sourceLength-2,"Traversal approached source successor/deck transition");}
                var centre=region.RoadPoint(road,at,out _);
                Check(Mathf.Abs(c.RoadSupportHeight-centre.y)<1&&Vector3.Distance(now,Guide(at,out _))<3,"Source-owned lane/level excursion");
                var aim=Guide(Mathf.Clamp(at+direction*8,Mathf.Min(begin,end),Mathf.Max(begin,end)),out _);
                var local=c.transform.InverseTransformPoint(aim);float angle=Mathf.Atan2(2*c.Metrics.Wheelbase*local.x,Mathf.Max(1,local.x*local.x+local.z*local.z))*Mathf.Rad2Deg;
                s.Input.Steer=Mathf.Clamp(angle/Mathf.Lerp(30,10,Mathf.Clamp01(c.AbsoluteSpeed/48)),-1,1);float target=remaining<12?Mathf.Clamp(remaining*.4f,0,4):6;
                foreach(var traffic in FindObjectsByType<TrafficCar>(FindObjectsSortMode.None))
                {var relative=c.transform.InverseTransformPoint(traffic.PhysicsPosition);if(relative.z>0&&relative.z<25&&Mathf.Abs(relative.x)<1.9f&&Mathf.Abs(relative.y)<2)target=Mathf.Min(target,Mathf.Max(0,(relative.z-8)/1.8f));}
                s.Input.Throttle=c.AbsoluteSpeed<target&&remaining>2?.3f:0;s.Input.Brake=c.AbsoluteSpeed>target+.15f||remaining<=2?.65f:0;
                Check(remaining>=-3,"Guide endpoint overshoot");samples++;
                if(Time.realtimeSinceStartupAsDouble>=next)
                {
                    next+=1;history.Add(new JObject{["seconds"]=Time.realtimeSinceStartupAsDouble-began,["position"]=V(now),["station"]=at,["speedMph"]=c.AbsoluteSpeed*DrivingMath.MphPerMetreSecond,["groundedWheels"]=c.WheelGrounded.Count(x=>x),["contactPoints"]=new JArray(c.ContactPoints.Select(p=>(JToken)V(p))),["throttle"]=s.Input.Throttle,["brake"]=s.Input.Brake,["steer"]=s.Input.Steer,["streamingBrake"]=c.StreamingBrake,["coverageReason"]=s.World.AutomaticWorld.CoverageReason,["damage"]=c.Damage});Save("ordinary-traversal");
                }
                if(!captured&&travelled>25){yield return new WaitForEndOfFrame();Capture("driving");captured=true;}
                if(remaining<=2&&c.AbsoluteSpeed<.2f)break;
            }
            s.Input.Throttle=0;s.Input.Brake=1;s.Input.Steer=0;
            if(LaneMode)Check(travelled>=85&&travelled<=100&&samples>100&&captured,"Bounded 85-100 m lane-transition physical traversal incomplete");
            else Check(travelled>=50&&travelled<=100&&samples>100&&captured,"Bounded 50-100 m physical traversal incomplete");
            report["traversal"]=new JObject{["metres"]=travelled,["physicalSamples"]=samples,["maxSpeedMph"]=maximumSpeed*DrivingMath.MphPerMetreSecond,["damageBefore"]=damage,["damageAfter"]=s.Car.Damage,["initialPlacementCount"]=1};
            if(LaneMode)((JObject)report["coverage"])["physicalTraversal"]=true;
            yield return new WaitForEndOfFrame();Capture("stopped-road");
        }
        Vector3 Guide(float at,out Vector3 forward){var p=region.RoadPoint(road,at,out forward);return region.DrivingLanePoint(road,p,forward*direction,out forward);}
        readonly struct Bands
        {
            public readonly float Left,Right,PavedLeft,PavedRight;public readonly int Lanes;
            public Bands(float left,float right,float pavedLeft,float pavedRight,int lanes){Left=left;Right=right;PavedLeft=pavedLeft;PavedRight=pavedRight;Lanes=lanes;}
        }
        Bands Section(float at)
        {
            if(LaneProfile.Has(road)){var p=LaneProfile.At(road,at);return new Bands(p.Left,p.Right,p.PavedLeft,p.PavedRight,p.Lanes);}
            // RoadCrossSection.RoadSurfaceRows: running ribbon around source way;
            // scalar roadCentreOffset describes paved envelope, not running centre.
            float travel=feature.travelWidth>0?feature.travelWidth:feature.width,half=travel*.5f;
            return new Bands(-half,half,-half-feature.shoulderLeft,half+feature.shoulderRight,feature.laneCount>0?feature.laneCount:Mathf.Max(1,Mathf.RoundToInt(travel/3.3f)));
        }
        float SourceAt(float at)=>LaneProfile.Has(road)?LaneProfile.GeoSourceStation(road,at):LaneProfile.StationAt(feature,region.RoadPoint(road,at,out _));
        void Select()
        {
            string requested=Arg("-earthUnscriptedBeta33RoadSource");int considered=0;
            var maps=renderer.ResidentAreas.OrderBy(m=>new Vector2((m.coreMinX+m.coreMaxX)*.5f-s.Car.Body.position.x,(m.coreMinZ+m.coreMaxZ)*.5f-s.Car.Body.position.z).sqrMagnitude).Take(2).ToArray();
            var candidates=(from m in maps from b in m.mappedBarriers??Array.Empty<Native.MappedBarrier>()
                where b.points!=null&&b.points.Length>1&&b.association!=null&&b.association.IndexOf("median",StringComparison.OrdinalIgnoreCase)>=0
                from f in m.features??Array.Empty<Native.Feature>()
                where f.category=="road"&&(requested==null||f.sourceId==requested)&&f.sourceId==b.roadSourceId&&f.layer==b.layer&&!f.bridge&&!f.tunnel&&(f.shoulderLeft>0||f.shoulderRight>0)
                orderby (b.points[b.points.Length/2]-s.Car.Body.position).sqrMagnitude select new { f,b }).Take(40);
            foreach(var candidate in candidates)
            {
                Guard();considered++;var b=candidate.b;var f=candidate.f;var midpoint=b.points[b.points.Length/2];
                foreach(var r in region.roads.Where(r=>r.NativeSourceWay==f.sourceId&&r.layer==f.layer).Take(8))
                {
                    float at=region.RoadProgress(r,midpoint);int dir=r.oneWay<0?-1:1;float a=at-dir*35,z=at+dir*35;
                    if(Mathf.Min(a,z)<8||Mathf.Max(a,z)>r.length-8)continue;
                    road=r;direction=dir;begin=a;end=z;feature=f;barrier=b;
                    var p=Guide(begin,out var forward);bool published=true;
                    for(int i=0;i<=7;i++)published&=renderer.HasGeometryAt(Guide(Mathf.Lerp(begin,end,i/7f),out _));
                    bool safe=published&&s.Car.TryInitializeSupportedRest(p,Quaternion.LookRotation(forward,Vector3.up),out _,out _,false);
                    if(queries.Count<40)queries.Add(new JObject{["source"]=f.sourceId,["barrier"]=b.id,["published"]=published,["safeOccupiedStaticQuery"]=safe});
                    if(!safe||Mathf.Abs(midpoint.y-region.RoadPoint(r,at,out _).y)>1)continue;
                    report["fixture"]=new JObject{["source"]=f.sourceId,["road"]=r.id,["kind"]=f.kind,["layer"]=f.layer,["level"]=f.level,["beginLocalStation"]=a,["endLocalStation"]=z,["laneSections"]=f.laneSections?.Length??0,["lanes"]=Section(at).Lanes,["crossSectionContract"]=LaneProfile.Has(r)?"production LaneProfile":"production scalar RoadCrossSection: running centre=source way; paved centre=roadCentreOffset",["pavedCentreOffset"]=f.roadCentreOffset,["travelWidth"]=f.travelWidth,["shoulderLeft"]=f.shoulderLeft,["shoulderRight"]=f.shoulderRight,["shoulderSource"]=f.shoulderSource,["shoulderProvenanceWarning"]="GB fallback/profile widths are estimates unless explicitly sourced; never surveyed",["barrier"]=b.id,["barrierMapped"]=b.mapped,["barrierProvenance"]=b.provenance,["barrierAssociation"]=b.association,["barrierLayer"]=b.layer,["sameSourceBarrierPieces"]=maps.Sum(m=>(m.mappedBarriers??Array.Empty<Native.MappedBarrier>()).Count(x=>x.roadSourceId==f.sourceId&&x.layer==f.layer)),["selectionCandidates"]=considered,["residentMapsInspected"]=maps.Length};return;
                }
            }
            throw new InvalidOperationException("No published, clear, source-owned same-level shoulder/median 70 m fixture; excluded owners cannot establish positive evidence");
        }
        // Opt-in fixture only. Do not modify selection, guidance or rendering in ordinary QA/play.
        float LocalAtSource(float source)
        {
            float low=0,high=road.length;
            Check(SourceAt(low)<=source+.02f&&SourceAt(high)>=source-.02f,"Resident road does not cover requested source station");
            for(int i=0;i<24;i++){float mid=(low+high)*.5f;if(SourceAt(mid)<source)low=mid;else high=mid;}
            return (low+high)*.5f;
        }
        void SelectLaneTransition()
        {
            string source=laneMode=="add"?"158416746":"84192334";
            Check(Arg("-earthUnscriptedBeta33RoadSource")==null||Arg("-earthUnscriptedBeta33RoadSource")==source,"Explicit lane fixture source mismatch");
            var maps=renderer.ResidentAreas.ToArray();int attempts=0;
            foreach(var f in maps.SelectMany(m=>m.features??Array.Empty<Native.Feature>()).Where(f=>f.category=="road"&&f.sourceId==source&&f.layer==0&&!f.bridge&&!f.tunnel&&f.oneway&&LaneProfile.Has(f)))
            foreach(var r in region.roads.Where(r=>r.NativeSourceWay==source&&r.layer==0&&!r.bridge&&!r.tunnel&&r.oneWay==1&&LaneProfile.Has(r)))
            {
                Guard();if(++attempts>32)throw new InvalidOperationException("Lane fixture selection budget exceeded");
                road=r;feature=f;direction=1;
                if(SourceAt(0)>.02f||SourceAt(r.length)<98)continue;
                begin=LocalAtSource(8);end=LocalAtSource(98);
                var initial=Guide(begin,out var forward);bool published=true;
                for(int i=0;i<=12;i++)published&=renderer.HasGeometryAt(Guide(Mathf.Lerp(begin,end,i/12f),out _));
                bool safe=published&&s.Car.TryInitializeSupportedRest(initial,Quaternion.LookRotation(forward,Vector3.up),out _,out _,false);
                queries.Add(new JObject{["source"]=source,["road"]=r.id,["published"]=published,["safeOccupiedStaticQuery"]=safe});if(!safe)continue;
                var associated=maps.SelectMany(m=>m.mappedBarriers??Array.Empty<Native.MappedBarrier>()).Where(b=>b.roadSourceId==source&&b.layer==0&&b.points!=null&&b.points.Length>1).ToArray();
                barrier=associated.FirstOrDefault(b=>b.association!=null&&b.association.IndexOf("median",StringComparison.OrdinalIgnoreCase)>=0);
                report["mode"]="lane-transition-"+laneMode;
                report["coverage"]=new JObject{["laneTransitionStatic"]=false,["physicalTraversal"]=false,["shoulder"]=false,["medianBarrier"]=false,["shoulderAbsent"]=f.shoulderLeft<=0&&f.shoulderRight<=0,["medianBarrierAbsent"]=barrier==null,["islands"]=false,["stackedLevels"]=false,["successorLayer"]=false};
                report["fixture"]=new JObject{["source"]=source,["road"]=r.id,["kind"]=f.kind,["layer"]=f.layer,["level"]=f.level,["sourceLength"]=f.sourceLength,["beginSourceStation"]=8,["endSourceStation"]=98,["beginLocalStation"]=begin,["endLocalStation"]=end,["laneSections"]=f.laneSections.Length,["laneThroughMap"]=f.laneThroughMap==null?null:new JArray(f.laneThroughMap),["laneDirections"]=f.laneDirections==null?null:new JArray(f.laneDirections),["shoulderLeft"]=f.shoulderLeft,["shoulderRight"]=f.shoulderRight,["shoulderSource"]=f.shoulderSource,["associatedBarrierPieces"]=associated.Length,["barrier"]=barrier?.id,["barrierMapped"]=barrier==null?JValue.CreateNull():(JToken)barrier.mapped,["barrierProvenance"]=barrier?.provenance,["barrierAssociation"]=barrier?.association,["staticSourceEnd"]=laneMode=="add"?93.8784f:f.laneSections[f.laneSections.Length-1].station,["physicalSuccessorExcluded"]=true};
                return;
            }
            throw new InvalidOperationException("Requested retained ground one-way lane-transition source is not resident, fully published and clear; no substitute fixture is accepted");
        }
        Vector3 ProfilePoint(float local,float offset)
        {
            var p=region.RoadPoint(road,local,out var tangent);p+=Vector3.Cross(Vector3.up,tangent).normalized*offset;
            p.y=region.RoadSurfaceHeightForRoad(road,p.x,p.z);return p;
        }
        // Inspect this asphalt mesh itself outside the profile too: another road's
        // asphalt must not turn an unpaved island or a stacked deck into evidence.
        bool SameAsphaltAt(MeshCollider collider,Vector3 p)
        {return collider&&collider.Raycast(new Ray(p+Vector3.up*.8f,Vector3.down),out var h,1.6f)&&Mathf.Abs(h.point.y-p.y)<.3f;}
        JObject AsphaltEdgeTriangle(RaycastHit hit,int side)
        {
            var collider=hit.collider as MeshCollider;var mesh=collider.sharedMesh;
            Check(mesh.isReadable&&hit.triangleIndex>=0,"Actual asphalt edge triangle unavailable");
            var indices=mesh.triangles;var vertices=mesh.vertices;int index=hit.triangleIndex*3;
            Check(index+2<indices.Length,"Invalid physical asphalt triangle index");
            var evidence=new JArray();bool touchesEdge=false;
            for(int i=0;i<3;i++)
            {
                var point=collider.transform.TransformPoint(vertices[indices[index+i]]);float at=region.RoadProgress(road,point);
                var centre=region.RoadPoint(road,at,out var tangent);var profile=LaneProfile.At(road,at);float offset=Vector3.Dot(point-centre,Vector3.Cross(Vector3.up,tangent).normalized);
                float edge=side<0?profile.PavedLeft:profile.PavedRight;
                Check(offset>=profile.PavedLeft-.15f&&offset<=profile.PavedRight+.15f,"Actual asphalt edge triangle exceeds retained source envelope");
                touchesEdge|=Mathf.Abs(offset-edge)<.15f;
                evidence.Add(new JObject{["point"]=V(point),["sourceStation"]=SourceAt(at),["offset"]=offset,["expectedPavedEdge"]=edge});
            }
            Check(touchesEdge,"Actual asphalt triangle does not align to the retained paved edge");
            return new JObject{["triangle"]=hit.triangleIndex,["vertices"]=evidence};
        }
        // Static source-endpoint classification only: never used by physical traversal.
        // Read existing production geometry/topology; unknown structure fails closed.
        JObject JunctionOwnerReceipt(float source,float at,Vector3 guide,GeoRegion.VehicleRoadProjection projection)
        {
            var receipt=new JObject{["verified"]=false,["status"]="same-source-owner",["actualRoadID"]=projection.Road?.id,["actualSource"]=projection.Road?.NativeSourceWay};
            if(projection.Road==null){receipt["status"]="missing-projection-owner";return receipt;}
            var actual=projection.Road;
            if(actual.NativeSourceWay==road.NativeSourceWay)return receipt;
            receipt["status"]="unsupported-unverified-endpoint-owner";
            bool Require(bool okay,string why){if(!okay)receipt["reason"]=why;return okay;}
            bool start=Mathf.Abs(source)<=.03f;float expectedAt=start?0:road.length;
            if(!Require((start||Mathf.Abs(source-feature.sourceLength)<=.03f)&&Mathf.Abs(at-expectedAt)<=.03f,"Not an exact source and resident-road endpoint"))return receipt;
            string node=start?road.start:road.end;receipt["sharedNode"]=node;
            if(!Require(node!=null&&node.StartsWith("osm:",StringComparison.Ordinal)&&road.sourceNodeIds!=null&&road.sourceNodeIds.Length==road.points.Length&&road.sourceNodeIds[start?0:road.sourceNodeIds.Length-1]==node,"Missing explicit OSM source endpoint"))return receipt;
            bool actualStart=actual.start==node;
            if(!Require((actualStart||actual.end==node)&&region.RoadsAtJunction(node).Any(r=>ReferenceEquals(r,road))&&region.RoadsAtJunction(node).Any(r=>ReferenceEquals(r,actual))&&actual.sourceNodeIds!=null&&actual.sourceNodeIds.Length==actual.points.Length&&actual.sourceNodeIds[actualStart?0:actual.sourceNodeIds.Length-1]==node,"Actual owner is not linked by the source OSM graph"))return receipt;
            // Fixture is forward-only. At its start, actual must arrive; at its end, actual must leave.
            int actualDirection=start?(actualStart?-1:1):(actualStart?1:-1);
            receipt["actualDirection"]=actualDirection;receipt["expectedDirection"]=direction;
            if(!Require(direction==1&&road.oneWay==1&&actual.oneWay==actualDirection,"Legal one-way continuation is not proven"))return receipt;
            if(!Require(road.layer==0&&actual.layer==road.layer&&!road.bridge&&!actual.bridge&&!region.IsEffectiveBridgeDeck(road)&&!region.IsEffectiveBridgeDeck(actual)&&!road.tunnel&&!actual.tunnel,"Unsupported bridge, tunnel or non-ground endpoint"))return receipt;
            float actualAt=actualStart?0:actual.length;receipt["actualEndpointStation"]=actualAt;
            receipt["actualProjectionStation"]=projection.Source.SourceDistance;
            if(!Require(Mathf.Abs(projection.Source.SourceDistance-actualAt)<=.03f,"Actual projection is not at the shared endpoint"))return receipt;
            var expectedCentre=region.RoadPoint(road,expectedAt,out var expectedTangent);
            var actualCentre=region.RoadPoint(actual,actualAt,out var actualTangent);
            float centreGap=Vector3.Distance(expectedCentre,actualCentre),dot=Vector3.Dot(expectedTangent*direction,actualTangent*actualDirection);
            receipt["centreGap"]=centreGap;receipt["tangentDot"]=dot;receipt["actualCentre"]=V(actualCentre);receipt["expectedCentre"]=V(expectedCentre);
            if(!Require(centreGap<=.05f&&Mathf.Abs(expectedCentre.y-actualCentre.y)<=.05f&&dot>.98f,"Endpoint centreline/height/tangent mismatch"))return receipt;
            var candidates=renderer.ResidentAreas.SelectMany(m=>m.features??Array.Empty<Native.Feature>()).Where(f=>f.category=="road"&&f.sourceId==actual.NativeSourceWay&&f.sourceNodeIds!=null&&f.points!=null&&f.sourceNodeIds.Length==f.points.Length&&Enumerable.Range(0,f.points.Length).Any(i=>f.sourceNodeIds[i]==node&&Vector3.Distance(f.points[i],actualCentre)<=.05f)).ToArray();
            if(!Require(candidates.Length>0&&feature.sourceNodeIds!=null&&feature.points!=null&&feature.sourceNodeIds.Length==feature.points.Length&&feature.sourceNodeIds[start?0:feature.sourceNodeIds.Length-1]==node&&Vector3.Distance(feature.points[start?0:feature.points.Length-1],expectedCentre)<=.05f,"Missing resident native source-node evidence"))return receipt;
            if(!Require(candidates.All(f=>f.layer==actual.layer&&!f.bridge&&!f.tunnel&&f.oneway&&(string.IsNullOrEmpty(f.level)||f.level=="0")&&string.Equals(f.level,feature.level,StringComparison.Ordinal)),"Native structure/level/direction evidence conflicts"))return receipt;
            var native=candidates[0];receipt["nativeOwnerFeature"]=native.id;receipt["nativeLevelRaw"]=native.level;receipt["expectedNativeLevelRaw"]=feature.level;
            var actualLane=region.DrivingLanePoint(actual,actualCentre,actualTangent*actualDirection,out var actualForward);
            float laneGap=Vector3.Distance(guide,actualLane);receipt["actualDrivingLanePoint"]=V(actualLane);receipt["laneCentreGap"]=laneGap;
            if(!Require(laneGap<=.05f&&Vector3.Dot(actualForward,expectedTangent*direction)>.98f,"Actual production driving lane centre does not coincide"))return receipt;
            var expectedProfile=LaneProfile.At(road,at);float left,right,pavedLeft,pavedRight;int active=-1,identity=-1;
            if(LaneProfile.Has(actual))
            {
                var profile=LaneProfile.At(actual,actualAt);left=profile.Left;right=profile.Right;pavedLeft=profile.PavedLeft;pavedRight=profile.PavedRight;
                float offset=Vector3.Dot(actualLane-actualCentre,Vector3.Cross(Vector3.up,actualTangent).normalized);
                for(int i=0;i<profile.Lanes;i++)
                    if(profile.Edge(i+1)-profile.Edge(i)>=.5f&&Mathf.Abs(offset-(profile.Edge(i)+profile.Edge(i+1))*.5f)<=.05f&&actual.NativeLaneDirections!=null&&i<actual.NativeLaneDirections.Length&&actual.NativeLaneDirections[i]==actualDirection&&actual.NativeLaneThroughMap!=null&&i<actual.NativeLaneThroughMap.Length&&actual.NativeLaneThroughMap[i]>=0){active=i;identity=actual.NativeLaneThroughMap[i];break;}
            }
            else
            {
                // Scalar native profiles have no taper identity: accept only uniform, explicit lanes.
                float travel=native.travelWidth;left=-travel*.5f;right=travel*.5f;pavedLeft=left-native.shoulderLeft;pavedRight=right+native.shoulderRight;
                float offset=Vector3.Dot(actualLane-actualCentre,Vector3.Cross(Vector3.up,actualTangent).normalized);
                if(native.laneCount>0&&travel>0&&!native.hasVariableLane&&!native.laneControl&&(native.laneSections==null||native.laneSections.Length==0))
                    for(int i=0;i<native.laneCount;i++)if(travel/native.laneCount>=.5f&&Mathf.Abs(offset-(left+(i+.5f)*travel/native.laneCount))<=.05f){active=i;identity=i;break;}
            }
            receipt["actualActiveLane"]=active;receipt["actualContinuingIdentity"]=identity;
            if(!Require(active>=0&&identity>=0,"Actual owner continuing legal lane is unproven"))return receipt;
            Vector3 Edge(Vector3 c,Vector3 t,float offset)=>c+Vector3.Cross(Vector3.up,t).normalized*offset;
            float expectedLeft=actualDirection>0?expectedProfile.PavedLeft:-expectedProfile.PavedRight,expectedRight=actualDirection>0?expectedProfile.PavedRight:-expectedProfile.PavedLeft;
            float leftGap=Vector3.Distance(Edge(actualCentre,actualTangent,pavedLeft),Edge(expectedCentre,expectedTangent*actualDirection,expectedLeft));
            float rightGap=Vector3.Distance(Edge(actualCentre,actualTangent,pavedRight),Edge(expectedCentre,expectedTangent*actualDirection,expectedRight));
            receipt["pavedLeftGap"]=leftGap;receipt["pavedRightGap"]=rightGap;receipt["actualRunningLeft"]=left;receipt["actualRunningRight"]=right;
            receipt["actualPavedLeft"]=pavedLeft;receipt["actualPavedRight"]=pavedRight;
            float surface=region.RoadSurfaceHeightForRoad(actual,guide.x,guide.z);
            receipt["actualNamedSurfaceHeight"]=surface;
            if(!Require(projection.OnRoad&&Mathf.Abs(projection.Source.Width-expectedProfile.PavedWidth)<=.05f&&Mathf.Abs((pavedRight-pavedLeft)-expectedProfile.PavedWidth)<=.05f&&leftGap<=.05f&&rightGap<=.05f&&Mathf.Abs(surface-guide.y)<=.05f&&Mathf.Abs(projection.SurfaceHeight-guide.y)<=.05f&&projection.SurfaceHeightGap<=.05f,"Actual paved boundary/width/surface evidence mismatch"))return receipt;
            receipt["verified"]=true;receipt["status"]="verified-ground-shared-osm-endpoint-owner";return receipt;
        }
        void ProbeLaneTransition()
        {
            float finish=laneMode=="add"?93.8784f:feature.laneSections[feature.laneSections.Length-1].station;
            Check(finish>40&&finish<feature.sourceLength+.02f,"Invalid retained profile coverage");
            var first=LaneProfile.At(feature.laneSections,0);var last=LaneProfile.At(feature.laneSections,finish);
            Check(first.Lanes==3&&last.Lanes==3&&feature.laneThroughMap!=null&&feature.laneThroughMap.SequenceEqual(new[]{-1,0,1})&&road.NativeLaneThroughMap!=null&&road.NativeLaneThroughMap.SequenceEqual(new[]{-1,0,1}),"Retained fixture lane identities changed");
            Check(Mathf.Abs((last.Left-first.Left)-(laneMode=="add"?-3.2f:3.2f))<.05f,"Retained outer lane add/drop amplitude changed");
            var knots=new JArray();
            foreach(var section in feature.laneSections.Where(x=>x.station<=finish+.001f))
            {
                Check(section.laneEdges!=null&&section.laneEdges.Length==4,"Lane section cardinality changed");
                for(int i=1;i<4;i++)Check(Mathf.Abs(section.laneEdges[i]-new[]{-3.4f,0,3.4f}[i-1])<.02f,"Continuing lane edge moved through taper");
                for(int i=0;i<3;i++)Check(section.laneEdges[i]<=section.laneEdges[i+1],"Crossed lane boundaries");
                knots.Add(new JObject{["sourceStation"]=section.station,["edges"]=new JArray(section.laneEdges),["pavedLeft"]=section.pavedLeft,["pavedRight"]=section.pavedRight,["source"]=section.source});
            }
            report["retainedProfileKnots"]=knots;
            var samples=new JArray();var painted=new bool[2];int outerPaint=0;
            for(int sample=0;sample<=12;sample++)
            {
                Guard();float source=Mathf.Lerp(0,finish,sample/12f),at=LocalAtSource(source);var profile=LaneProfile.At(road,at);var native=LaneProfile.At(feature.laneSections,source);
                for(int i=0;i<=3;i++)Check(Mathf.Abs(profile.Edge(i)-native.Edge(i))<.025f,"Gameplay/emitted source lane section alignment mismatch");
                Check(Mathf.Abs(profile.PavedLeft-native.PavedLeft)<.025f&&Mathf.Abs(profile.PavedRight-native.PavedRight)<.025f,"Gameplay/emitted paved profile mismatch");
                var asphalt=new JArray();
                foreach(int side in new[]{-1,1})
                {
                    float edge=side<0?profile.PavedLeft:profile.PavedRight;
                    var inside=ProfilePoint(at,edge-side*.15f);bool hit=Ground(inside,out var h);
                    Check(renderer.HasGeometryAt(inside)&&hit,"Actual emitted visible asphalt/collider missing inside profile edge");
                    var outside=ProfilePoint(at,edge+side*.2f);bool ownerContinues=SameAsphaltAt(h.collider as MeshCollider,outside);
                    // Tile batches may contain other same-height roads; report every outside
                    // hit and classify with the physical-level production projection.
                    var outProjection=region.ProjectRoadForVehicle(outside+Vector3.up*.5f,outside.y);
                    bool ownerProjection=outProjection.Road!=null&&outProjection.Road.NativeSourceWay==road.NativeSourceWay&&outProjection.Road.layer==road.layer&&outProjection.OnRoad;
                    Check(!ownerProjection,"Production projection extends this source beyond its paved edge");
                    asphalt.Add(new JObject{["side"]=side,["inside"]=V(inside),["physicalHit"]=hit,["collider"]=h.collider.name,["mesh"]=((MeshCollider)h.collider).sharedMesh.name,["actualEdgeTriangle"]=AsphaltEdgeTriangle(h,side),["outside"]=V(outside),["sameBatchOutsideHit"]=ownerContinues,["outsideProjectionSource"]=outProjection.Road?.NativeSourceWay,["outsideProjectionLayer"]=outProjection.Road==null?JValue.CreateNull():(JToken)outProjection.Road.layer,["outsideProjectionOnRoad"]=outProjection.OnRoad});
                    float boundary=side<0?profile.Left+.12f:profile.Right-.12f;
                    bool paint=MarkingAt(ProfilePoint(at,boundary),out var evidence);if(paint)outerPaint++;
                    asphalt.Add(new JObject{["side"]=side,["runningBoundaryOffset"]=boundary,["emittedPaintHit"]=paint,["triangle"]=evidence});
                }
                var guide=Guide(at,out _);var centre=region.RoadPoint(road,at,out var tangent);float offset=Vector3.Dot(guide-centre,Vector3.Cross(Vector3.up,tangent).normalized);int selected=-1;bool anyThrough=false;
                for(int lane=0;lane<3;lane++)
                {
                    float width=profile.Edge(lane+1)-profile.Edge(lane);int travel=road.NativeLaneDirections!=null&&lane<road.NativeLaneDirections.Length?road.NativeLaneDirections[lane]:direction;
                    int identity=road.NativeLaneThroughMap!=null&&lane<road.NativeLaneThroughMap.Length?road.NativeLaneThroughMap[lane]:lane;
                    if(width>=.5f&&travel==direction&&identity>=0)anyThrough=true;
                    if(width>=.5f&&travel==direction&&Mathf.Abs(offset-(profile.Edge(lane)+profile.Edge(lane+1))*.5f)<.06f)selected=lane;
                    if(lane>0&&width>=.2f&&profile.Edge(lane)-profile.Edge(lane-1)>=.2f&&MarkingAt(ProfilePoint(at,profile.Edge(lane)),out var evidence)){painted[lane-1]=true;asphalt.Add(new JObject{["internalBoundary"]=lane,["triangle"]=evidence});}
                }
                Check(selected>=0,"Production guidance is not at an active legal lane centre");
                int through=road.NativeLaneThroughMap!=null&&selected<road.NativeLaneThroughMap.Length?road.NativeLaneThroughMap[selected]:selected;
                Check(!anyThrough||through>=0,"Production guidance selected added/dropped lane despite active continuing lane");
                Check(Ground(guide,out _),"Production guidance has no actual four-wheel road surface ribbon");
                var projection=region.ProjectRoadForVehicle(guide+Vector3.up*.5f,guide.y);
                var junctionOwner=JunctionOwnerReceipt(source,at,guide,projection);
                samples.Add(new JObject{["junctionOwnerReceipt"]=junctionOwner,["sourceStation"]=source,["localStation"]=at,["edges"]=new JArray(Enumerable.Range(0,4).Select(i=>(JToken)profile.Edge(i))),["continuingCentres"]=new JArray((profile.Edge(1)+profile.Edge(2))*.5f,(profile.Edge(2)+profile.Edge(3))*.5f),["actualGuide"]=V(guide),["guideOffset"]=offset,["selectedActiveLane"]=selected,["selectedThroughIdentity"]=through,["projectionOnRoad"]=projection.OnRoad,["projectionSurfaceHeightGap"]=projection.SurfaceHeightGap,["projectionRoadID"]=projection.Road?.id,["projectionSourceRaw"]=projection.Road?.NativeSourceWay,["projectionLayerRaw"]=projection.Road==null?JValue.CreateNull():(JToken)projection.Road.layer,["expectedRoadID"]=road.id,["expectedSource"]=road.NativeSourceWay,["expectedPavedWidth"]=profile.PavedWidth,["expectedGuideHeight"]=guide.y,["projectionWidth"]=projection.Source.Width,["projectionSurfaceHeight"]=projection.SurfaceHeight,["asphaltAndPaint"]=asphalt});
                report["laneTransitionSamples"]=samples;Save("static-lane-transition-probes");
                Check(projection.OnRoad&&projection.Road!=null&&(projection.Road.NativeSourceWay==road.NativeSourceWay||(bool)junctionOwner["verified"])&&projection.Road.layer==road.layer&&Mathf.Abs(projection.Source.Width-profile.PavedWidth)<.1f&&Mathf.Abs(projection.SurfaceHeight-guide.y)<.1f,"Actual production vehicle projection lost source/local width/physical level");
            }
            Check(outerPaint>=20&&painted.All(x=>x),"Insufficient actual emitted outer/internal lane paint evidence");
            ProbeShoulders();if(barrier!=null)ProbeBarrier();
            bool shoulderCoverage=shoulders.Count>=6&&shoulders.All(x=>(bool)x["pavedHit"]&&(bool)x["solidBoundaryMesh"]);
            bool barrierCoverage=barriers.Any(x=>(bool)x["physicalHit"]);
            report["coverage"]=new JObject{["laneTransitionStatic"]=true,["physicalTraversal"]=false,["shoulder"]=shoulderCoverage,["medianBarrier"]=barrierCoverage,["shoulderAbsent"]=shoulders.Count==0,["medianBarrierAbsent"]=barrier==null,["islands"]=false,["stackedLevels"]=false,["successorLayer"]=false};
            if(shoulders.Count>0)Check(shoulderCoverage,"Present shoulder failed actual support/paint evidence");
            if(barrier!=null)Check(barrierCoverage,"Present median barrier failed actual physical evidence");
        }
        bool Ground(Vector3 p,out RaycastHit hit)
        {
            hit=default;var hits=Physics.RaycastAll(p+Vector3.up*.8f,Vector3.down,1.6f,~0,QueryTriggerInteraction.Ignore).OrderBy(x=>x.distance);
            foreach(var h in hits){if(h.transform.IsChildOf(s.Car.transform))continue;hit=h;var mesh=h.collider as MeshCollider;var filter=h.collider.GetComponent<MeshFilter>();var visual=h.collider.GetComponent<Renderer>();return !h.rigidbody&&h.collider.name=="Road asphalt"&&h.transform.IsChildOf(renderer.transform)&&mesh&&filter&&mesh.sharedMesh==filter.sharedMesh&&visual&&visual.enabled&&Mathf.Abs(h.point.y-p.y)<.3f&&h.normal.y>.85f;}
            return false;
        }
        // Read existing emitted marking triangles: no diagnostic collider or geometry is created.
        bool MarkingAt(Vector3 p,out JObject evidence)
        {
            evidence=null;int tested=0;
            foreach(var filter in renderer.GetComponentsInChildren<MeshFilter>().Where(x=>x.name=="Road markings"&&x.sharedMesh&&x.GetComponent<Renderer>()&&x.GetComponent<Renderer>().enabled))
            {
                var bounds=filter.GetComponent<Renderer>().bounds;bounds.Expand(.5f);if(!bounds.Contains(p))continue;
                var material=filter.GetComponent<Renderer>().sharedMaterial;Check(material,"Published marking material missing");var color=material.HasProperty("_BaseColor")?material.GetColor("_BaseColor"):material.HasProperty("_Color")?material.GetColor("_Color"):Color.clear;
                Check(Mathf.Min(color.r,Mathf.Min(color.g,color.b))>.65f&&Mathf.Max(color.r,Mathf.Max(color.g,color.b))-Mathf.Min(color.r,Mathf.Min(color.g,color.b))<.2f,"Actual boundary marking material is not pale white");
                var mesh=filter.sharedMesh;Check(mesh.isReadable,"Published markings mesh unavailable for bounded read-only validation");var vertices=mesh.vertices;var triangles=mesh.triangles;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    Check(++tested<=200000,"Marking triangle read budget exceeded");
                    var a=filter.transform.TransformPoint(vertices[triangles[i]]);var b=filter.transform.TransformPoint(vertices[triangles[i+1]]);var c=filter.transform.TransformPoint(vertices[triangles[i+2]]);
                    var u=b-a;var v=c-a;var w=p-a;float determinant=u.x*v.z-u.z*v.x;if(Mathf.Abs(determinant)<1e-8f)continue;
                    float x=(w.x*v.z-w.z*v.x)/determinant,y=(u.x*w.z-u.z*w.x)/determinant;
                    if(x>=-.002f&&y>=-.002f&&x+y<=1.002f&&Mathf.Abs((a+u*x+v*y).y-p.y)<.15f){evidence=new JObject{["mesh"]=mesh.name,["triangle"]=i/3,["vertices"]=new JArray(V(a),V(b),V(c)),["point"]=V(p),["material"]=material.name,["materialRgb"]=new JArray(color.r,color.g,color.b)};return true;}
                }
            }
            return false;
        }
        void ProbeShoulders()
        {
            foreach(float t in new[]{.1f,.25f,.4f,.6f,.75f,.9f})
            {
                float at=Mathf.Lerp(begin,end,t);var p=region.RoadPoint(road,at,out var tangent);var right=Vector3.Cross(Vector3.up,tangent).normalized;var profile=Section(at);
                foreach(int sign in new[]{-1,1})
                {
                    float inner=sign<0?profile.Left:profile.Right,outer=sign<0?profile.PavedLeft:profile.PavedRight;if(Mathf.Abs(outer-inner)<.5f)continue;
                    var q=p+right*((inner+outer)*.5f);bool published=renderer.HasGeometryAt(q);bool hit=published&&Ground(q,out _);
                    JObject marking=null;float matchedInset=-1;
                    // Bound discovery to the production edge stripe band; retain actual triangle evidence.
                    foreach(float inset in new[]{.12f,.18f,.06f,.24f,.3f,0f,.35f})
                    {var boundary=p+right*(inner-sign*inset);boundary.y=region.RoadSurfaceHeightForRoad(road,boundary.x,boundary.z);if(MarkingAt(boundary,out marking)){matchedInset=inset;break;}}
                    bool solid=marking!=null;
                    shoulders.Add(new JObject{["station"]=at,["sourceStation"]=SourceAt(at),["side"]=sign,["laneEdge"]=inner,["pavedEdge"]=outer,["width"]=Mathf.Abs(outer-inner),["point"]=V(q),["published"]=published,["pavedHit"]=hit,["solidBoundaryMesh"]=solid,["actualMarkingInset"]=matchedInset,["markingTriangle"]=marking});
                }
            }
        }
        void ProbeBarrier()
        {
            var points=barrier.points;int attempts=0;
            foreach(int i in Enumerable.Range(1,points.Length-1).OrderBy(j=>((points[j-1]+points[j])*.5f-Guide((begin+end)*.5f,out _)).sqrMagnitude).Take(32))
            {
                var a=points[i-1];var b=points[i];float first=barrier.sourceStations!=null&&barrier.sourceStations.Length==points.Length?barrier.sourceStations[i-1]:0;
                float last=barrier.sourceStations!=null&&barrier.sourceStations.Length==points.Length?barrier.sourceStations[i]:Vector3.Distance(a,b);
                foreach(float station in Enumerable.Range(0,Mathf.Min(128,Mathf.Max(0,Mathf.CeilToInt((last-first)/2)))).Select(j=>Mathf.Ceil(first/2)*2+j*2).Where(x=>x<last).OrderBy(x=>Mathf.Abs(x-SourceAt((begin+end)*.5f))).Take(32-attempts))
                {
                    Guard();attempts++;var p=Vector3.Lerp(a,b,Mathf.InverseLerp(first,last,station));float at=region.RoadProgress(road,p);var centre=region.RoadPoint(road,at,out var tangent);var profile=Section(at);
                    if(at<Mathf.Min(begin,end)-8||at>Mathf.Max(begin,end)+8)continue;
                    var right=Vector3.Cross(Vector3.up,tangent).normalized;float offset=Vector3.Dot(p-centre,right);
                    Check(Mathf.Abs(p.y-centre.y)<1&&!(offset>profile.Left-barrier.width*.5f&&offset<profile.Right+barrier.width*.5f),"Barrier intersects running lane or another deck");
                    var side=Vector3.Cross(Vector3.up,b-a).normalized;var origin=p-side*(barrier.width*.5f+1)+Vector3.up*.4f;bool published=renderer.HasGeometryAt(p);
                    var hits=Physics.RaycastAll(origin,side,barrier.width+2,~0,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance).ToArray();
                    var hit=hits.FirstOrDefault(h=>!h.transform.IsChildOf(s.Car.transform));bool physical=published&&hit.collider&&!hit.rigidbody&&hit.transform.IsChildOf(renderer.transform)&&hit.collider.name.StartsWith("Mapped ",StringComparison.Ordinal)&&hit.collider.name.EndsWith(" road barriers",StringComparison.Ordinal)&&Mathf.Abs(hit.point.y-(p.y+.4f))<.03f&&new Vector2(hit.point.x-p.x,hit.point.z-p.z).magnitude<barrier.width+.12f;
                    var meshCollider=hit.collider as MeshCollider;var visible=hit.collider?hit.collider.GetComponent<MeshFilter>():null;var visual=hit.collider?hit.collider.GetComponent<Renderer>():null;physical=physical&&meshCollider&&visible&&meshCollider.sharedMesh==visible.sharedMesh&&visual&&visual.enabled;
                    barriers.Add(new JObject{["point"]=V(p),["sourceStation"]=station,["heightAboveGround"]=.4f,["sourceLayer"]=barrier.layer,["mapped"]=barrier.mapped,["published"]=published,["physicalHit"]=physical,["collider"]=hit.collider?hit.collider.name:null,["colliderLayer"]=hit.collider?(JToken)hit.collider.gameObject.layer:JValue.CreateNull(),["colliderMesh"]=hit.collider is MeshCollider mc&&mc.sharedMesh?mc.sharedMesh.name:null});
                }
            }
        }
        void Capture(string label)
        {
            Check(!s.Menu&&s.DrivePresentationReady&&Camera.main,"Actual driving camera/presentation required before capture");
            var texture=ScreenCapture.CaptureScreenshotAsTexture();Check(texture,"Native screenshot missing");
            try{string name="beta33-road-"+GameGraphics.Name+"-"+label+".png";File.WriteAllBytes(Path.Combine(output,name),texture.EncodeToPNG());report[label+"Image"]=new JObject{["png"]=name,["width"]=texture.width,["height"]=texture.height,["menu"]=s.Menu,["presentationReady"]=s.DrivePresentationReady,["position"]=V(s.Car.Body.position),["manualVisualReviewRequired"]=true};}finally{Destroy(texture);}
        }
    }
}
