using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Explicit, disposable-profile QA. Ordinary launches never install this owner.
    public sealed class WorldLocationNativeProof:MonoBehaviour
    {
        public const string Flag="-earthUnscriptedWorldLocationProof";
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        readonly JObject report=new JObject{["qualified"]=false,["manualVisualReviewRequired"]=true};
        readonly JArray history=new JArray();readonly List<string> errors=new List<string>();
        GameSession session;BetaLocationVerification.SurfaceRoute route;string output,way;
        double deadline;bool savedInput,inputEnabled;float begin,finish;
        static string Arg(string flag){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,flag);return i<0?null:i+1<a.Length?a[i+1]:throw new ArgumentException("Missing "+flag);}
        static void Need(bool value,string why){if(!value)throw new InvalidOperationException(why);}
        static JArray V(Vector3 p)=>new JArray(p.x,p.y,p.z);
        static Vector2Int Tile(Vector3 p)=>new Vector2Int(Mathf.FloorToInt(p.x/1536),Mathf.FloorToInt(p.z/1536));
        void Awake()
        {
            var args=Environment.GetCommandLineArgs();
            Need(Requested&&SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&!BenchmarkDrives.Active,"Explicit isolated automatic-world QA required");
            Need(Guid.TryParseExact(Arg("-earthUnscriptedBetaSmoke"),"N",out var nonce),"Fresh smoke nonce required");
            Need(PrivateBetaProductRoot.Active,"Existing private product storage admission required");
            Need(Guid.TryParseExact(Arg("-earthUnscriptedSharedProfile"),"N",out var shared)&&shared!=nonce,"Separate disposable shared-profile token required");
            output=SinglePlayerBeta.VerificationOutput;
            Need(Path.GetFullPath(output)==Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+nonce.ToString("N"))),"Nonce output mismatch");
            var profileRoot=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+shared.ToString("N"));
            Need(Path.GetFullPath(PlayerProfile.StoragePath)==Path.GetFullPath(Path.Combine(profileRoot,"BetaData/beta-save.json")),"Isolated save required");
            string specPath=Arg(Flag);var spec=JObject.Parse(File.ReadAllText(specPath));way=(string)spec["sourceWay"];Need(!string.IsNullOrEmpty(way),"Exact mapped road source required");
            var owner=JObject.Parse(File.ReadAllText(Path.Combine(profileRoot,"world-location-owner.json")));
            string specHash;using(var sha=SHA256.Create())specHash=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(specPath))).Replace("-","").ToLowerInvariant();
            Need((string)owner["sharedProfile"]==shared.ToString("N")&&(string)owner["smokeNonce"]==nonce.ToString("N")&&(string)owner["specSHA256"]==specHash,"Coordinator-owned location test profile marker required");
            using(var claim=new FileStream(Path.Combine(output,"world-location-claim"),FileMode.CreateNew,FileAccess.Write))claim.WriteByte(1);
            report["specification"]=spec;report["history"]=history;report["setupPolicy"]="One supported-rest placement; actual dynamic car, ordinary session.Input, full collision/streaming validation; no generated geometry substitution";
            deadline=Time.realtimeSinceStartupAsDouble+900;Application.logMessageReceived+=Log;
        }
        void Log(string text,string stack,LogType type){if((type==LogType.Error||type==LogType.Exception)&&errors.Count<20)errors.Add(text.Substring(0,Math.Min(text.Length,1200)));}
        void OnDestroy(){Application.logMessageReceived-=Log;if(session&&savedInput)session.Input.enabled=inputEnabled;}
        void Guard(){Need(Time.realtimeSinceStartupAsDouble<deadline,"Native location verification deadline");Need(!File.Exists(Path.Combine(output,"cancel-world-location")),"Coordinator cancellation");}
        void Save(string stage){report["stage"]=stage;report["errors"]=new JArray(errors);File.WriteAllText(Path.Combine(output,"world-location-result.json"),report.ToString());}
        IEnumerator Start()
        {
            Exception failure=null;var stack=new Stack<IEnumerator>();stack.Push(Exercise());
            while(stack.Count>0)
            {
                bool more=false;object next=null;
                try{Guard();more=stack.Peek().MoveNext();if(more)next=stack.Peek().Current;}catch(Exception e){failure=e;}
                if(failure!=null)break;
                if(!more){(stack.Pop() as IDisposable)?.Dispose();continue;}
                if(next is IEnumerator nested)stack.Push(nested);else yield return next;
            }
            while(stack.Count>0)(stack.Pop() as IDisposable)?.Dispose();
            if(session&&session.Input){session.Input.Throttle=0;session.Input.Brake=1;session.Input.Steer=0;}
            report["rawFunctionalPass"]=failure==null&&errors.Count==0;report["failure"]=failure?.ToString();
            report["notVerified"]=new JArray("Native PNG review and source alignment inspection required","Other streets/structures outside the captured resident area","Survey accuracy of approximate or source-dependent elevation");
            if(failure!=null)
            {
                report["failurePreparationEvidence"]=BetaInitialPreparationEvidence.Capture(session,session?.World?.AutomaticWorld?.Renderer);
                if(session&&session.Car)
                {
                    var car=session.Car;
                    report["failureVehicleState"]=new JObject{["position"]=V(car.Body.position),["forward"]=V(car.transform.forward),["velocity"]=V(car.Body.linearVelocity),["speed"]=car.AbsoluteSpeed,["grounded"]=new JArray(car.WheelGrounded),["surfaces"]=new JArray(car.ContactSurfaceNames),["contacts"]=new JArray(car.ContactPoints.Select(p=>V(p))),["streamingBrake"]=car.StreamingBrake,["streamingSpeedLimit"]=float.IsPositiveInfinity(car.StreamingSpeedLimit)?-1:car.StreamingSpeedLimit,["damage"]=car.Damage};
                }
            }
            Save(failure==null?"functional-complete-awaiting-visual-review":"failed");
            File.WriteAllText(Path.Combine(output,"result.json"),report.ToString());Application.Quit(failure==null&&errors.Count==0?0:3);
        }
        void Select(GeoRegion region)
        {
            var roads=region.roads.Where(r=>r.NativeSourceWay==way&&r.points?.Length>=2&&r.length>1).ToArray();
            Need(roads.Length>0,"Requested source way absent from published native road graph");
            var first=roads.OrderBy(r=>r.points.Min(p=>new Vector2(p.x,p.z).sqrMagnitude)).First();
            var legs=new List<GeoRoad>{first};var used=new HashSet<string>{first.id};
            for(int pass=0;pass<64;pass++)
            {
                var next=roads.FirstOrDefault(r=>!used.Contains(r.id)&&r.end==legs[0].start);
                if(next==null)break;legs.Insert(0,next);used.Add(next.id);
            }
            for(int pass=0;pass<64;pass++)
            {
                var next=roads.FirstOrDefault(r=>!used.Contains(r.id)&&r.start==legs[legs.Count-1].end);
                if(next==null)break;legs.Add(next);used.Add(next.id);
            }
            route=new BetaLocationVerification.SurfaceRoute(region,legs.ToArray(),legs.Select(_=>1).ToArray());
            float nearest=float.PositiveInfinity,cross=-1;
            for(float at=2;at<route.Length-2;at+=1)
            {
                if(Tile(route.At(at))==Tile(route.At(at+1)))continue;
                var point=route.At(at);float distance=new Vector2(point.x,point.z).sqrMagnitude;
                if(distance<nearest){nearest=distance;cross=at+.5f;}
            }
            Need(cross>=0,"No actual source-lane crossing of a streamed core boundary");
            begin=Mathf.Max(2,cross-8);finish=Mathf.Min(route.Length-2,cross+60);
            Need(finish-begin>=15&&Tile(route.At(begin))!=Tile(route.At(finish)),"Source route too short or turns back across the boundary");
            report["route"]=new JObject{["sourceWay"]=way,["legs"]=new JArray(legs.Select(r=>r.id)),["begin"]=begin,["end"]=finish,["length"]=route.Length,["expectedStart"]=V(route.At(begin)),["expectedEnd"]=V(route.At(finish))};
        }
        bool Asphalt(Vector3 point)
        {
            foreach(var hit in Physics.RaycastAll(point+Vector3.up*.8f,Vector3.down,1.6f,~0,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
            {
                if(hit.transform.IsChildOf(session.Car.transform))continue;
                var mesh=hit.collider as MeshCollider;var filter=hit.collider.GetComponent<MeshFilter>();var visual=hit.collider.GetComponent<Renderer>();
                return !hit.rigidbody&&hit.collider.name=="Road asphalt"&&hit.transform.IsChildOf(session.World.AutomaticWorld.Renderer.transform)&&mesh&&filter&&mesh.sharedMesh==filter.sharedMesh&&visual&&visual.enabled&&Mathf.Abs(hit.point.y-point.y)<.3f&&hit.normal.y>.85f;
            }
            return false;
        }
        IEnumerator Exercise()
        {
            Save("waiting-world-startup");
            while(!(session=FindFirstObjectByType<GameSession>())||!session.BootReady||!session.DrivePresentationReady)
            {Guard();Need(SinglePlayerBeta.StartupError==null,SinglePlayerBeta.StartupError);if(session)Need(!session.BootFailed,session.BootStatus);yield return null;}
            var host=session.World.AutomaticWorld;Need(host&&host.Ready&&!session.World.IsCircuit&&!session.Network.Active,"Normal native automatic free drive required");
            var renderer=host.Renderer;report["initialPreparationEvidence"]=BetaInitialPreparationEvidence.Capture(session,renderer);
            report["residentFeatures"]=new JObject{["areas"]=renderer.ResidentAreas.Count(),["bridges"]=renderer.ResidentAreas.Sum(m=>m.features.Count(f=>f.bridge)),["tunnels"]=renderer.ResidentAreas.Sum(m=>m.features.Count(f=>f.tunnel)),["buildings"]=renderer.ResidentAreas.Sum(m=>m.buildings?.Length??0)};
            Select(session.World.Route.Region);session.SetMenu(true);
            Need(session.Car.TryInitializeSupportedRest(route.At(begin),route.Rotation(begin),out var why,out var missing),"Supported rest refused: "+why+"; missing="+missing);
            savedInput=true;inputEnabled=session.Input.enabled;session.Input.enabled=false;session.Car.StartLocked=false;session.Input.Throttle=0;session.Input.Brake=1;session.Input.Steer=0;session.SetMenu(false);
            var rest=session.Car.Body.position;float restDamage=session.Car.Damage;double settle=Time.fixedTimeAsDouble+.24;
            while(Time.fixedTimeAsDouble<settle)
            {
                yield return new WaitForFixedUpdate();Guard();
                Need(Vector3.Distance(rest,session.Car.Body.position)<.25f&&Mathf.Abs(session.Car.Damage-restDamage)<.001f&&session.Car.AbsoluteSpeed<.5f,"Stationary physical support moved or damaged vehicle");
                foreach(var point in session.Car.ContactPoints)Need(Asphalt(point),"Initial physical asphalt support missing");
            }
            float damage=session.Car.Damage;var start=session.Car.Body.position;var previous=start;var startTile=Tile(start);bool crossed=false,captured=false;float travelled=0;int ticks=0;double began=Time.realtimeSinceStartupAsDouble,next=began;
            yield return new WaitForEndOfFrame();ScreenCapture.CaptureScreenshot(Path.Combine(output,"world-start.png"));
            deadline=Time.realtimeSinceStartupAsDouble+90;
            float throttle=0,powerIntegral=0;
            while(true)
            {
                yield return new WaitForFixedUpdate();Guard();var car=session.Car;var now=car.Body.position;float delta=Vector3.Distance(previous,now);travelled+=delta;previous=now;ticks++;
                Need(delta<Mathf.Max(1,Time.fixedDeltaTime*12),"Physical position discontinuity");
                Need(!car.Body.isKinematic&&!car.NetworkDriven&&!session.Menu&&session.DrivePresentationReady,"Dynamic driving ownership lost");
                Need(car.WheelGrounded.All(x=>x)&&car.ContactSurfaceNames.All(x=>x=="Road asphalt"),"Four-wheel asphalt support lost");
                Need(Mathf.Abs(car.Damage-damage)<.001f&&Mathf.Abs(car.Body.linearVelocity.y)<3,"Damage or airborne vertical excursion");
                foreach(var point in car.ContactPoints)Need(Asphalt(point),"Independent physical asphalt ray missing");
                crossed|=Tile(now)!=startTile;float at=route.Closest(now),remaining=finish-at;
                Need(remaining>=-3&&Vector3.Distance(now,route.At(at))<3,"Physical source-lane excursion");
                var aim=route.At(Mathf.Min(finish,at+Mathf.Clamp(car.AbsoluteSpeed*1.2f,3,8)));var local=car.transform.InverseTransformPoint(aim);
                float angle=Mathf.Atan2(2*car.Metrics.Wheelbase*local.x,Mathf.Max(1,local.x*local.x+local.z*local.z))*Mathf.Rad2Deg;
                session.Input.Steer=Mathf.Clamp(angle/Mathf.Lerp(30,10,Mathf.Clamp01(car.AbsoluteSpeed/48)),-1,1);
                float target=remaining<12?Mathf.Clamp(remaining*.3f,0,3):3;
                // QA driver uses ordinary pedals. A constant .3 command could
                // settle at walking pace on an uphill start and time out despite
                // continuous support. Ramp requested power against speed error;
                // no vehicle force, pose, transmission or safety policy is changed.
                bool braking=car.AbsoluteSpeed>target+.15f||remaining<=2;
                // Retain enough ordinary pedal to overcome a slope/clutch at
                // the final walking-speed approach; proportional-only control
                // could otherwise settle below the automatic launch threshold.
                powerIntegral=braking?0:Mathf.Clamp(powerIntegral+(target-car.AbsoluteSpeed)*Time.fixedDeltaTime*.12f,0,.55f);
                throttle=braking?0:Mathf.MoveTowards(throttle,Mathf.Clamp01((target-car.AbsoluteSpeed)*.4f+powerIntegral),Time.fixedDeltaTime);
                session.Input.Throttle=remaining>2?throttle:0;session.Input.Brake=braking?.65f:0;
                if(Time.realtimeSinceStartupAsDouble>=next){next+=1;history.Add(new JObject{["seconds"]=Time.realtimeSinceStartupAsDouble-began,["position"]=V(now),["tileX"]=Tile(now).x,["tileZ"]=Tile(now).y,["speed"]=car.AbsoluteSpeed,["grounded"]=car.WheelGrounded.Count(x=>x),["coverageReason"]=host.CoverageReason,["streamingBrake"]=car.StreamingBrake,["damage"]=car.Damage,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["steer"]=session.Input.Steer,["targetSpeed"]=target,["remainingMetres"]=remaining,["engineRunning"]=car.PhysicalEngineRunning,["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear});Save("ordinary-physical-drive");}
                if(!captured&&crossed&&travelled>10){yield return new WaitForEndOfFrame();ScreenCapture.CaptureScreenshot(Path.Combine(output,"world-boundary-driving.png"));captured=true;}
                if(remaining<=2&&car.AbsoluteSpeed<.2f)break;
            }
            Need(crossed&&travelled>=15&&ticks>100&&captured,"Physical boundary traversal incomplete");
            report["drive"]=new JObject{["metres"]=travelled,["fixedSamples"]=ticks,["actualStreamBoundaryCrossed"]=crossed,["initialPlacementCount"]=1,["damageBefore"]=damage,["damageAfter"]=session.Car.Damage};
            report["finalPreparationEvidence"]=BetaInitialPreparationEvidence.Capture(session,renderer);
            session.Input.Throttle=0;session.Input.Brake=1;session.Input.Steer=0;yield return new WaitForEndOfFrame();ScreenCapture.CaptureScreenshot(Path.Combine(output,"world-stopped.png"));
        }
    }
}
