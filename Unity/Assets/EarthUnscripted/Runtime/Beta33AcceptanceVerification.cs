using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace EarthUnscripted
{
    // Installed only by the explicit beta CLI dispatcher, with nonce-scoped saves.
    public sealed class Beta33AcceptanceVerification : MonoBehaviour
    {
        public const string Flag="-earthUnscriptedBeta33Acceptance";
        const string LightingExperimentFlag="-earthUnscriptedBeta33LightingExperiment";
        bool LightingExperimentRequested=>Array.IndexOf(Environment.GetCommandLineArgs(),LightingExperimentFlag)>=0;
        GameObject lightingExperimentRoot;VolumeProfile lightingExperimentProfile;
        HDAdditionalCameraData lightingExperimentCamera;
        bool lightingExperimentCameraSaved,lightingExperimentCustomRendering,lightingExperimentSkyReflection,lightingExperimentSkyOverride;
        readonly Dictionary<HDAdditionalLightData,bool> lightingSpecularSaved=new Dictionary<HDAdditionalLightData,bool>();
        readonly Dictionary<Renderer,ShadowCastingMode> lightingLiningSaved=new Dictionary<Renderer,ShadowCastingMode>();
        readonly Dictionary<Material,(bool hasProperty,float property,bool keyword)> lightingFogSaved=new Dictionary<Material,(bool,float,bool)>();
        readonly Dictionary<Renderer,(LightProbeUsage lightProbe,ReflectionProbeUsage reflectionProbe)> lightingProbeSaved=new Dictionary<Renderer,(LightProbeUsage,ReflectionProbeUsage)>();
        const string TransparentBakedGiFlag="_EarthUnscriptedQATransparentBakedGI";
        bool lightingBakedGiSaved;float lightingBakedGiValue;
        HDAdditionalCameraData lightingSsrCamera;bool lightingSsrSaved,lightingSsrValue,lightingSsrMask;
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        readonly JArray cases=new JArray(),probes=new JArray();
        readonly List<string> errors=new List<string>();
        readonly List<GameObject> fixtures=new List<GameObject>();
        GameSession s; string output,mode; double deadline; bool qualified=true;
        static JArray V(Vector3 p)=>new JArray(p.x,p.y,p.z);
        static void Require(bool value,string reason){if(!value)throw new InvalidOperationException(reason);}
        void Awake()
        {
            if(!Requested||!SinglePlayerBeta.Enabled||SinglePlayerBeta.VerificationOutput==null){enabled=false;throw new InvalidOperationException("Explicit isolated Beta33 acceptance required");}
            output=SinglePlayerBeta.VerificationOutput;deadline=Time.realtimeSinceStartupAsDouble+600;
            // Shared/reused profiles are deliberately disallowed for these destructive fixtures.
            Require(Path.GetFullPath(SinglePlayerBeta.DataRoot).StartsWith(Path.GetFullPath(output)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Acceptance requires a fresh disposable profile");
            Application.logMessageReceived+=Log;
        }
        void Log(string text,string stack,LogType kind){if((kind==LogType.Error||kind==LogType.Exception)&&errors.Count<50)errors.Add(text+"\n"+stack);}
        void OnDestroy(){DestroyLightingExperiment();Application.logMessageReceived-=Log;foreach(var go in fixtures)if(go)Destroy(go);}
        string Arg(string key,string fallback){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,key);return i<0?fallback:i+1<a.Length?a[i+1]:throw new ArgumentException("Missing "+key);}
        void Guard(){if(Time.realtimeSinceStartupAsDouble>deadline)throw new TimeoutException("Beta33 bounded scenario deadline");if(File.Exists(Path.Combine(output,"cancel-beta33")))throw new OperationCanceledException("Coordinator cancellation");}
        void Write(string name,JToken value)=>File.WriteAllText(Path.Combine(output,name),value.ToString());
        void Progress(string stage)=>Write("beta33-progress.json",new JObject{["stage"]=stage,["mode"]=mode,["graphics"]=GameGraphics.Name,["realtime"]=Time.realtimeSinceStartupAsDouble,["cases"]=cases,["probes"]=probes});
        IEnumerator Start()
        {
            Exception failure=null;var work=new Stack<IEnumerator>();work.Push(Exercise());
            while(work.Count>0)
            {
                object item=null;bool more=false;
                try{Guard();more=work.Peek().MoveNext();if(more)item=work.Peek().Current;}catch(Exception e){failure=e;}
                if(failure!=null)break;
                if(!more){(work.Pop() as IDisposable)?.Dispose();continue;}
                if(item is IEnumerator child)work.Push(child);else yield return item;
            }
            while(work.Count>0){try{(work.Pop() as IDisposable)?.Dispose();}catch(Exception e){errors.Add(e.ToString());}}
            DestroyLightingExperiment();
            if(s&&s.Car){s.Car.NetworkThrottle=s.Car.NetworkBrake=0;s.Car.NetworkDriven=false;s.SetMenu(true);}
            foreach(var go in fixtures)if(go)Destroy(go);
            yield return new WaitForEndOfFrame();Capture(failure==null?"finished":"failure");
            bool passed=failure==null&&errors.Count==0&&qualified;
            Write("beta33-result.json",new JObject{["schema"]=1,["passed"]=passed,["qualified"]=qualified&&failure==null,["failure"]=failure?.ToString(),["errors"]=new JArray(errors),["mode"]=mode,["graphics"]=GameGraphics.Name,["version"]=Application.version,["cases"]=cases,["probes"]=probes,["notVerified"]=new JArray("Full physical Bristol 78km benchmark","Other graphics pipeline (requires separate native launch)","Screenshot visual correctness requires coordinator review","Normal/private career data never accessed")});
            Write("result.json",JObject.Parse(File.ReadAllText(Path.Combine(output,"beta33-result.json"))));
            Application.Quit(passed?0:3);
        }
        IEnumerator Exercise()
        {
            deadline=Time.realtimeSinceStartupAsDouble+600;mode=Arg("-earthUnscriptedBeta33Mode","all");
            Require(new[]{"all","recovery","offroad","tunnel","map"}.Contains(mode),"Unknown Beta33 mode");
            Require(!LightingExperimentRequested||(mode=="tunnel"&&GameGraphics.HighDefinition),"Lighting experiment requires explicit tunnel-only HD acceptance mode");
            while(!(s=FindFirstObjectByType<GameSession>())||!s.BootReady){Guard();if(SinglePlayerBeta.StartupError!=null)throw new IOException(SinglePlayerBeta.StartupError);if(s&&s.BootFailed)throw new IOException(s.BootStatus);yield return null;}
            Require(s.World.AutomaticWorld&&s.World.AutomaticWorld.Ready&&!s.World.IsCircuit&&!s.Network.Active,"Real automatic free drive required");
            Require(Path.GetFullPath(PlayerProfile.StoragePath).StartsWith(Path.GetFullPath(SinglePlayerBeta.DataRoot)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Profile escaped disposable root");
            Require(Path.GetFullPath(CareerStorage.Folder).StartsWith(Path.GetFullPath(SinglePlayerBeta.DataRoot)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Career escaped disposable root");
            Require(s.SaveCareer(0,"Disposable Beta33 acceptance"),"Disposable career save failed");s.Profile.volume=0;
            if(mode=="all"||mode=="recovery"){deadline=Time.realtimeSinceStartupAsDouble+180;yield return Recovery();}
            if(mode=="all"||mode=="offroad"){deadline=Time.realtimeSinceStartupAsDouble+150;yield return Offroad();}
            if(mode=="all"||mode=="tunnel"){deadline=Time.realtimeSinceStartupAsDouble+150;yield return Tunnel();}
            if(mode=="all"||mode=="map"){deadline=Time.realtimeSinceStartupAsDouble+310;yield return Map();}
        }
        JObject Capture(string label,bool measure=false)
        {
            var image=ScreenCapture.CaptureScreenshotAsTexture();if(!image)return null;
            try
            {
                string name="beta33-"+GameGraphics.Name+"-"+label+".png";
                File.WriteAllBytes(Path.Combine(output,name),image.EncodeToPNG());
                var result=new JObject{["png"]=name,["width"]=image.width,["height"]=image.height};
                if(measure)
                {
                    // Bounded screen-encoded RGB samples, not physical luminance.
                    // Crop excludes most HUD; identical rectangle for every variant.
                    int count=0,white=0;double sum=0;int step=Mathf.Max(1,Mathf.Max(image.width,image.height)/160);
                    for(int y=image.height/5;y<image.height*4/5;y+=step)
                        for(int x=image.width/5;x<image.width*4/5;x+=step)
                        {var c=image.GetPixel(x,y);sum+=.2126*c.r+.7152*c.g+.0722*c.b;if(c.r>=.9f&&c.g>=.9f&&c.b>=.9f)white++;count++;}
                    result["screenEncodedRgbCrop"]=new JObject{["rectNormalized"]=new JArray(.2,.2,.6,.6),["samples"]=count,["meanRec709WeightedRgb"]=sum/Math.Max(1,count),["allChannelsAtLeastPoint9Fraction"]=(double)white/Math.Max(1,count)};
                }
                return result;
            }
            finally{Destroy(image);}
        }
        IEnumerator WaitPreparation(){while(s.PreparingStart){Guard();yield return null;}}
        GameObject Block(Vector3 p,Quaternion rotation)
        {
            var go=new GameObject("Disposable Beta33 occupied target");go.transform.SetPositionAndRotation(p+Vector3.up*.7f,rotation);
            go.layer=8;var body=go.AddComponent<Rigidbody>();body.isKinematic=true;
            var box=go.AddComponent<BoxCollider>();box.size=new Vector3(2.5f,1.2f,5.5f);fixtures.Add(go);Physics.SyncTransforms();return go;
        }
        bool FitCurrent()=>s.Car.TryInitializeSupportedRest(new Vector3(s.Car.Body.position.x,s.Car.RoadSupportHeight,s.Car.Body.position.z),s.Car.Body.rotation,out _,out _,false);
        IEnumerator Recovery()
        {
            Progress("recovery-fixture");var c=s.Car;
            // Let the real session remember an actual supported road, then pause.
            s.SetMenu(false);double until=Time.realtimeSinceStartupAsDouble+1;
            while(Time.realtimeSinceStartupAsDouble<until){Guard();yield return null;}s.SetMenu(true);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            Require((bool)typeof(GameSession).GetField("hasAutomaticSafeRoad",flags).GetValue(s),"No actual remembered recovery road");
            var target=(Vector3)typeof(GameSession).GetField("automaticSafeRoad",flags).GetValue(s);
            var heading=(Quaternion)typeof(GameSession).GetField("automaticSafeHeading",flags).GetValue(s);
            // Setup only: find a distinct supported site without changing recovery memory.
            bool moved=false;foreach(float offset in new[]{12f,-12f,24f,-24f})if(c.TryInitializeSupportedRest(target+heading*Vector3.forward*offset,heading,out _,out _)){moved=true;break;}
            Require(moved,"No distinct supported recovery fixture start");
            var blocker=Block(target,heading);c.ReplicaDamage(17.25f);
            var before=c.Body.position;var rotation=c.Body.rotation;var velocity=c.Body.linearVelocity;var angular=c.Body.angularVelocity;float damage=c.Damage;
            bool targetRejected=!c.TryInitializeSupportedRest(target,heading,out string reason,out _,false);
            Require(targetRejected,"Occupied target fixture did not reject supported-rest placement");
            s.Recover();yield return WaitPreparation();s.SetMenu(true);
            bool unchanged=Vector3.Distance(before,c.Body.position)<.001f;
            bool transaction=unchanged?Quaternion.Angle(rotation,c.Body.rotation)<.01f&&Vector3.Distance(velocity,c.Body.linearVelocity)<.001f&&Vector3.Distance(angular,c.Body.angularVelocity)<.001f:FitCurrent()&&Vector3.Distance(c.Body.position,target)<205;
            var row=new JObject{["scenario"]="occupied recovery",["passed"]=transaction&&Mathf.Abs(c.Damage-damage)<.001f,["refusedTransactionally"]=unchanged,["occupiedTarget"]=V(target),["targetRejection"]=reason,["before"]=V(before),["after"]=V(c.Body.position),["damageBefore"]=damage,["damageAfter"]=c.Damage,["notice"]=s.Notice};cases.Add(row);Progress("recovery-result");
            Destroy(blocker);yield return null;Require((bool)row["passed"],"Recovery clearance, transaction or damage preservation failed");
            int builtIn=s.Profile.garage.Active.model==0?1:0;var garage=s.Profile.garage.Clone();
            if(!garage.cars.Any(x=>x.model==builtIn&&string.IsNullOrEmpty(x.packVehicleId)))garage.cars.Add(new OwnedCar{id=Guid.NewGuid().ToString("N"),model=builtIn,damage=9});
            s.Profile.garage=garage;Require(s.Profile.Save(),"Disposable built-in ownership seed save failed");
            yield return Swap(builtIn,"built-in");
            var large=ImportedVehicleCatalogue.Entries.Where(e=>VehiclePackLibrary.ForModel(e.Model)!=null).OrderByDescending(e=>e.Settings.ColliderWidth*e.Settings.ColliderLength).FirstOrDefault();
            Require(large!=null,"No available public large car for occupied swap acceptance");
            s.Economy.AddCredits(1000000);yield return Swap(large.Model,large.Settings.Id);
        }
        IEnumerator Swap(int model,string label)
        {
            s.SetMenu(true);var c=s.Car;var before=c.Body.position;var rotation=c.Body.rotation;var velocity=c.Body.linearVelocity;var angular=c.Body.angularVelocity;
            var active=s.Profile.garage.activeId;int credits=s.Economy.Credits;float damage=c.Damage;
            var blocker=Block(new Vector3(before.x,c.RoadSupportHeight,before.z),rotation);
            bool selected=s.SelectPackVehicle(model);
            bool okay=selected?FitCurrent()&&Vector3.Distance(before,c.Body.position)<205:s.Profile.garage.activeId==active&&s.Economy.Credits==credits&&Vector3.Distance(before,c.Body.position)<.001f&&Quaternion.Angle(rotation,c.Body.rotation)<.01f&&Vector3.Distance(velocity,c.Body.linearVelocity)<.001f&&Vector3.Distance(angular,c.Body.angularVelocity)<.001f&&Mathf.Abs(c.Damage-damage)<.001f;
            cases.Add(new JObject{["scenario"]="occupied swap",["car"]=label,["model"]=model,["passed"]=okay,["selected"]=selected,["before"]=V(before),["after"]=V(c.Body.position),["notice"]=s.Notice});
            Progress("swap-result");Destroy(blocker);yield return null;Require(okay,"Occupied car swap was neither clear nor transactional");
        }
        bool Ground(Vector3 p,string name,out RaycastHit hit)
        {
            hit=default;float best=float.PositiveInfinity;
            foreach(var h in Physics.RaycastAll(p+Vector3.up,Vector3.down,2.25f,~0,QueryTriggerInteraction.Ignore))
            {if(h.transform.IsChildOf(s.Car.transform)||h.distance>=best)continue;best=h.distance;hit=h;}
            return best<float.PositiveInfinity&&!hit.rigidbody&&hit.collider.name==name&&hit.collider.transform.IsChildOf(s.World.AutomaticWorld.Renderer.transform)&&Mathf.Abs(hit.point.y-p.y)<.35f;
        }
        JObject PlacementObstruction(VehicleController c)
        {
            var d=c.LastPlacementObstruction;if(d==null)return null;
            string PathOf(Transform t)
            {
                var names=new List<string>();for(int depth=0;t&&depth<12;depth++,t=t.parent)names.Add(t.name.Length>128?t.name.Substring(0,128):t.name);
                names.Reverse();return string.Join("/",names);
            }
            JObject ColliderInfo(Collider hit)
            {
                if(!hit)return null;
                var mesh=hit as MeshCollider;
                return new JObject{["path"]=PathOf(hit.transform),["type"]=hit.GetType().Name,["entityId"]=hit.GetEntityId().ToString(),["layer"]=hit.gameObject.layer,["scene"]=hit.gameObject.scene.name,
                    ["boundsCentre"]=V(hit.bounds.center),["boundsSize"]=V(hit.bounds.size),["attachedRigidbody"]=hit.attachedRigidbody?PathOf(hit.attachedRigidbody.transform):null,
                    ["mesh"]=mesh&&mesh.sharedMesh?mesh.sharedMesh.name:null,["convex"]=mesh?(JToken)mesh.convex:JValue.CreateNull()};
            }
            return new JObject{["volume"]=d.Volume,["centre"]=V(d.Centre),["halfExtents"]=V(d.HalfExtents),["rotation"]=new JArray(d.Rotation.x,d.Rotation.y,d.Rotation.z,d.Rotation.w),
                ["collider"]=ColliderInfo(d.Collider),["supportCollider"]=ColliderInfo(d.SupportCollider),["sameAsTyreSupport"]=d.Collider&&d.Collider==d.SupportCollider};
        }
        IEnumerator Offroad()
        {
            Progress("offroad-search");s.SetMenu(true);Require(s.SelectPackVehicle(0),"Built-in offroad fixture selection failed: "+s.Notice);var c=s.Car;var region=s.World.Route.Region;Vector3 verge=default,asphalt=default;Quaternion heading=default;bool found=false;
            // Search only emitted, real nearby geometry. Lane profiles and prepared
            // widths describe the asphalt footprint; road.width may be a broad envelope.
            const int maximumProbes=1000;
            foreach(var road in region.roads.Where(r=>!r.bridge&&!r.tunnel&&r.points.Length>1).OrderBy(r=>(r.points[0]-c.Body.position).sqrMagnitude).Take(60))
            {
                if(probes.Count>=maximumProbes)break;
                for(float station=8;station<Mathf.Min(road.length-8,360)&&probes.Count<maximumProbes;station+=12)
                {
                    Guard();var centre=region.RoadPoint(road,station,out var forward);if(Vector3.Distance(centre,c.Body.position)>200)continue;
                    var side=Vector3.Cross(Vector3.up,forward).normalized;
                    float pavedWidth=region.EffectiveWidth(road,station),pavedCentre=LaneProfile.Has(road)?LaneProfile.At(road,station).PavedCentre:0;
                    if(pavedWidth<4)continue;
                    foreach(float sign in new[]{-1f,1f})
                    {
                        foreach(float clearance in new[]{.35f,1f,2f,3f})
                        {
                            if(probes.Count>=maximumProbes)break;Guard();
                            var aim=centre+side*pavedCentre;
                            var p=aim+side*sign*(pavedWidth*.5f+c.Metrics.ColliderLength*.5f+clearance);
                            var direction=Vector3.ProjectOnPlane(aim-p,Vector3.up).normalized;var q=Quaternion.LookRotation(direction);
                            bool terrain=Ground(p,"Terrain",out var ground),pavement=Ground(aim,"Road asphalt",out var roadHit);
                            bool ready=s.World.AutomaticWorld.Renderer.HasGeometryAt(p)&&s.World.AutomaticWorld.Renderer.HasGeometryAt(aim);
                            // A successful real terrain ray supplies the support elevation;
                            // the production solver still validates all four wheel rays.
                            var hint=terrain?ground.point:p;
                            bool supported=c.TryInitializeSupportedRest(hint,q,out string why,out bool missing,false);
                            var obstruction=PlacementObstruction(c);
                            var probe=new JObject{["road"]=road.id,["station"]=station,["verge"]=V(p),["supportHint"]=V(hint),["asphalt"]=V(aim),["pavedWidth"]=pavedWidth,["pavedCentre"]=pavedCentre,["clearance"]=clearance,["terrain"]=terrain,["pavement"]=pavement,["prepared"]=ready,["supported"]=supported,["reason"]=why,["supportMissing"]=missing,
                                ["privateQA"]=new JObject{["placementObstruction"]=obstruction}};probes.Add(probe);
                            if(terrain&&pavement&&ready&&supported&&Mathf.Abs(ground.point.y-roadHit.point.y)<=.35f)
                            {
                                // Both directions must pass the same production clearance
                                // check before this becomes a traversal fixture.
                                bool reverseSupported=c.TryInitializeSupportedRest(hint,q*Quaternion.Euler(0,180,0),out string reverseWhy,out _,false);
                                probe["reverseSupported"]=reverseSupported;probe["reverseReason"]=reverseWhy;
                                ((JObject)probe["privateQA"])["reversePlacementObstruction"]=PlacementObstruction(c);
                                if(reverseSupported){verge=ground.point;asphalt=roadHit.point;heading=q;found=true;break;}
                            }
                            yield return null;
                        }
                        if(found||probes.Count>=maximumProbes)break;
                    }
                    if(found)break;
                }
                if(found)break;
            }
            Progress("offroad-fixture");Require(found,"No physically prepared same-level supported real verge/asphalt fixture; failed probes retained");
            foreach(bool reverse in new[]{false,true})
            {
                s.SetMenu(true);var rotation=reverse?heading*Quaternion.Euler(0,180,0):heading;
                Require(c.TryInitializeSupportedRest(verge,rotation,out string why,out _),"Verge setup refused: "+why);
                c.NetworkDriven=true;c.NetworkThrottle=c.NetworkBrake=c.NetworkSteer=0;c.StartLocked=false;
                c.InitializeNetworkParking(false,c.NetworkParkingBrakeCommand+1);s.SetMenu(false);
                var initial=c.Body.position;var previous=initial;float distance=0,peak=0,airborne=0;float damage=c.Damage;bool reached=false;var samples=new JArray();
                double began=Time.realtimeSinceStartupAsDouble,next=began;
                while(Time.realtimeSinceStartupAsDouble-began<15)
                {
                    Guard();c.NetworkThrottle=reverse?0:.55f;c.NetworkBrake=reverse?.55f:0;
                    yield return null;
                    distance+=Vector3.Distance(previous,c.Body.position);previous=c.Body.position;peak=Mathf.Max(peak,c.AbsoluteSpeed);if(!c.Grounded)airborne+=Time.unscaledDeltaTime;
                    if(Time.realtimeSinceStartupAsDouble>=next){next+=.1;samples.Add(Sample());}
                    reached=c.WheelGrounded.Count(x=>x)==4&&c.ContactSurfaceNames.All(n=>n=="Road asphalt")&&Vector3.ProjectOnPlane(c.Body.position-asphalt,Vector3.up).magnitude<2;
                    if(reached||c.Damage>damage+.1f||c.AbsoluteSpeed>15||Mathf.Abs(c.Body.position.y-initial.y)>2)break;
                }
                c.NetworkThrottle=c.NetworkBrake=0;c.NetworkDriven=false;s.SetMenu(true);
                bool okay=reached&&distance>2&&peak>.5f&&peak<=15&&c.Damage<=damage+.1f&&airborne<.25f;
                cases.Add(new JObject{["scenario"]=reverse?"verge reverse to asphalt":"verge forward to asphalt",["passed"]=okay,["actualDistance"]=distance,["peakSpeed"]=peak,["airborneSeconds"]=airborne,["damageBefore"]=damage,["damageAfter"]=c.Damage,["reachedActualAsphalt"]=reached,["samples"]=samples,["setupOnlyTeleport"]=true});
                Progress("offroad-result");yield return new WaitForEndOfFrame();Capture(reverse?"verge-reverse":"verge-forward");Require(okay,"Physical verge traversal failed; retained samples include guard, support and impact state");
            }
        }
        JObject Sample()
        {
            var c=s.Car;return new JObject{["t"]=Time.realtimeSinceStartupAsDouble,["position"]=V(c.Body.position),["velocity"]=V(c.Body.linearVelocity),["speed"]=c.AbsoluteSpeed,["grounded"]=c.Grounded,["wheels"]=new JArray(c.WheelGrounded),["surfaces"]=new JArray(c.ContactSurfaceNames),["damage"]=c.Damage,["streamingBrake"]=c.StreamingBrake,["guardLimit"]=float.IsInfinity(c.StreamingSpeedLimit)?-1:c.StreamingSpeedLimit,["coverageReason"]=s.World.AutomaticWorld.CoverageReason,["parking"]=c.ParkingBrakeApplied,["impact"]=c.LastImpactObject};
        }
        JObject ProductionCoveredLightingObservation()
        {
            if(!GameGraphics.HighDefinition)return new JObject{["applicable"]=false};
            var service=FindFirstObjectByType<CoveredTunnelGraphics>();var camera=s.View?s.View.GetComponent<Camera>():null;
            if(!service||!camera)return new JObject{["applicable"]=true,["servicePresent"]=service!=null,["cameraPresent"]=camera!=null};
            var actual=HDCamera.GetOrCreate(camera);var exp=actual.volumeStack.GetComponent<Exposure>();var gi=actual.volumeStack.GetComponent<GlobalIllumination>();
            var data=camera.GetComponent<HDAdditionalCameraData>();
            return new JObject{["applicable"]=true,["insideLitBore"]=service.InsideLitBore,["boundToActualView"]=service.BoundCamera==camera,
                ["fixedExposure"]=exp.fixedExposure.value,["serviceExposure"]=service.CurrentExposure,["rayMiss"]=gi.rayMiss.value.ToString(),
                ["skyReflection"]=actual.frameSettings.IsEnabled(FrameSettingsField.SkyReflection),["ssgi"]=actual.frameSettings.IsEnabled(FrameSettingsField.SSGI),["ssr"]=actual.frameSettings.IsEnabled(FrameSettingsField.SSR),
                ["customPass"]=actual.frameSettings.IsEnabled(FrameSettingsField.CustomPass),["coveredRenderBindings"]=service.CoveredRenderBindings,["renderResets"]=service.CoveredRenderResets,
                ["reservedVolumeLayerIncluded"]=data&&(data.volumeLayerMask.value&CoveredTunnelGraphics.VolumeMask)!=0,["volumeAnchorOverride"]=data&&data.volumeAnchorOverride?data.volumeAnchorOverride.name:null,
                ["cpuAmbientUniformAfterFrame"]=Shader.GetGlobalFloat("_EarthUnscriptedCoveredAmbientSuppression")};
        }
        IEnumerator Tunnel()
        {
            Progress("tunnel-search");s.SetMenu(true);var lights=FindFirstObjectByType<TunnelLightingController>();Require(lights,"Actual tunnel lighting controller missing");
            var region=s.World.Route.Region;bool inside=false;Vector3 opening=default;bool haveOpening=false;GeoRoad selectedTunnel=null;float selectedStation=0;
            foreach(var road in region.roads.Where(r=>r.tunnel&&r.points.Length>1).OrderBy(r=>(r.points[0]-s.Car.Body.position).sqrMagnitude).Take(20))
            {
                foreach(float at in new[]{road.length*.5f,8,road.length-8})
                {Guard();var p=region.RoadPoint(road,at,out var forward);if(!s.World.AutomaticWorld.Renderer.HasGeometryAt(p))continue;if(!s.Car.TryInitializeSupportedRest(p,Quaternion.LookRotation(forward),out _,out _))continue;inside=true;selectedTunnel=road;selectedStation=at;break;}
                if(inside)break;yield return null;
            }
            Require(inside,"No prepared supported real tunnel fixture");
            float testHour=float.Parse(Arg("-earthUnscriptedBeta33TunnelHour","14"),System.Globalization.CultureInfo.InvariantCulture);
            Require(!float.IsNaN(testHour)&&!float.IsInfinity(testHour)&&testHour>=0&&testHour<24,"Invalid isolated tunnel test hour");
            s.Conditions.NetworkConditions(testHour,0,0,.2f,0);s.SetMenu(false);s.Car.StartLocked=true;
            // Let the ordinary camera, suspension and lighting updates observe the
            // stationary supported setup before capturing a visual-review frame.
            double settle=Time.realtimeSinceStartupAsDouble+3;
            while(Time.realtimeSinceStartupAsDouble<settle){Guard();yield return null;}
            double until=Time.realtimeSinceStartupAsDouble+12;
            while(Time.realtimeSinceStartupAsDouble<until&&lights.ActiveLights==0){Guard();yield return null;}
            if(GameGraphics.HighDefinition&&!LightingExperimentRequested)
            {
                var service=FindFirstObjectByType<CoveredTunnelGraphics>();double adapted=Time.realtimeSinceStartupAsDouble+12;
                while(service&&(!service.InsideLitBore||Mathf.Abs(service.CurrentExposure-4)>.05f||service.CoveredRenderBindings<2)&&Time.realtimeSinceStartupAsDouble<adapted){Guard();yield return null;}
                yield return new WaitForEndOfFrame();
            }
            bool covered=s.Conditions.Shelter?.Index?.Probe(s.Car.Body.position).Covered??false;
            var active=lights.GetComponentsInChildren<Light>().Where(l=>l.enabled).ToArray();
            bool okay=covered&&lights.FixtureCount>0&&lights.ActiveLights>0&&lights.ActiveLights<=TunnelLightingController.MaximumLights&&active.All(l=>l.shadows==LightShadows.None)&&lights.GetComponentsInChildren<Collider>().Length==0;
            var productionInside=ProductionCoveredLightingObservation();
            if(GameGraphics.HighDefinition&&!LightingExperimentRequested)
                okay=okay&&(bool?)productionInside["insideLitBore"]==true&&(bool?)productionInside["boundToActualView"]==true&&Mathf.Abs(((float?)productionInside["fixedExposure"]??-100)-4)<.05f&&(bool?)productionInside["skyReflection"]==false&&(string)productionInside["rayMiss"]==RayMarchingFallbackHierarchy.ReflectionProbes.ToString()&&(bool?)productionInside["ssgi"]==true&&(bool?)productionInside["ssr"]==true;
            cases.Add(new JObject{["productionCoveredLighting"]=productionInside,["scenario"]="actual tunnel fittings and local lights",["road"]=selectedTunnel?.id,["layer"]=selectedTunnel?.layer,["station"]=selectedStation,["position"]=V(s.Car.Body.position),["grounded"]=s.Car.Grounded,["contactSurfaces"]=new JArray(s.Car.ContactSurfaceNames),["passed"]=okay,["graphics"]=GameGraphics.Name,["covered"]=covered,["fixtures"]=lights.FixtureCount,["activeLights"]=lights.ActiveLights,["colliders"]=lights.GetComponentsInChildren<Collider>().Length,["visualReviewRequired"]=true});
            yield return new WaitForEndOfFrame();var baselineImage=Capture("tunnel-interior",LightingExperimentRequested);Progress("tunnel-interior");Require(okay,"Native tunnel fitting/light observation failed");
            if(LightingExperimentRequested)yield return TunnelLightingExperiment(baselineImage,lights,selectedTunnel,selectedStation);
            float expectedOpenDaylight=s.Conditions.Daylight;
            s.SetMenu(true);
            foreach(var road in region.roads.Where(r=>!r.tunnel&&!r.bridge&&r.points.Length>1).OrderBy(r=>(r.points[0]-s.Car.Body.position).sqrMagnitude).Take(40))
            {
                Guard();var p=region.RoadPoint(road,Mathf.Min(road.length*.5f,12),out var forward);
                if(!s.World.AutomaticWorld.Renderer.HasGeometryAt(p)||(s.Conditions.Shelter?.Index?.Probe(p).Covered??false))continue;
                if(s.Car.TryInitializeSupportedRest(p,Quaternion.LookRotation(forward),out _,out _)){opening=p;haveOpening=true;break;}yield return null;
            }
            Require(haveOpening,"No supported real open-road daylight fixture");s.SetMenu(false);until=Time.realtimeSinceStartupAsDouble+2.5;while(Time.realtimeSinceStartupAsDouble<until){Guard();yield return null;}
            bool outside=!(s.Conditions.Shelter?.Index?.Probe(s.Car.Body.position).Covered??false)&&lights.ActiveLights==0&&Mathf.Abs(s.Conditions.Daylight-expectedOpenDaylight)<.01f;
            yield return new WaitForEndOfFrame();var productionOutside=ProductionCoveredLightingObservation();
            if(GameGraphics.HighDefinition&&!LightingExperimentRequested)
            {
                float outdoorEV=Mathf.Lerp(2,14,Mathf.Pow(expectedOpenDaylight,.7f));
                outside=outside&&(bool?)productionOutside["insideLitBore"]==false&&(bool?)productionOutside["skyReflection"]==true&&
                    Mathf.Abs(((float?)productionOutside["fixedExposure"]??-100)-outdoorEV)<.1f&&(bool?)productionOutside["reservedVolumeLayerIncluded"]==false;
            }
            cases.Add(new JObject{["productionCoveredLighting"]=productionOutside,["scenario"]="open-road lighting restoration",["hour"]=testHour,["expectedDaylight"]=expectedOpenDaylight,["passed"]=outside,["position"]=V(opening),["daylight"]=s.Conditions.Daylight,["activeLights"]=lights.ActiveLights,["visualReviewRequired"]=true,["notVerified"]="Continuous portal traversal and different-height-bore rejection require additional native review"});
            qualified=false;yield return new WaitForEndOfFrame();Capture("tunnel-daylight");s.Car.StartLocked=false;s.SetMenu(true);Require(outside,"Tunnel lights remained enabled outside the bore");
        }
        bool RestoreLightingDiagnosticControls()
        {
            bool restored=true;
            if(lightingBakedGiSaved)
            {
                Shader.SetGlobalFloat(TransparentBakedGiFlag,lightingBakedGiValue);
                restored&=Mathf.Abs(Shader.GetGlobalFloat(TransparentBakedGiFlag)-lightingBakedGiValue)<.0001f;lightingBakedGiSaved=false;
            }
            foreach(var pair in lightingFogSaved)if(pair.Key)
            {
                if(pair.Value.hasProperty)pair.Key.SetFloat("_EnableFogOnTransparent",pair.Value.property);
                if(pair.Value.keyword)pair.Key.EnableKeyword("_ENABLE_FOG_ON_TRANSPARENT");else pair.Key.DisableKeyword("_ENABLE_FOG_ON_TRANSPARENT");
                restored&=(!pair.Value.hasProperty||Mathf.Abs(pair.Key.GetFloat("_EnableFogOnTransparent")-pair.Value.property)<.0001f)&&pair.Key.IsKeywordEnabled("_ENABLE_FOG_ON_TRANSPARENT")==pair.Value.keyword;
            }
            lightingFogSaved.Clear();
            foreach(var pair in lightingProbeSaved)if(pair.Key)
            {
                pair.Key.lightProbeUsage=pair.Value.lightProbe;
                restored&=pair.Key.lightProbeUsage==pair.Value.lightProbe&&pair.Key.reflectionProbeUsage==pair.Value.reflectionProbe;
            }
            lightingProbeSaved.Clear();
            foreach(var pair in lightingSpecularSaved)if(pair.Key){pair.Key.affectSpecular=pair.Value;restored&=pair.Key.affectSpecular==pair.Value;}
            lightingSpecularSaved.Clear();
            foreach(var pair in lightingLiningSaved)if(pair.Key){pair.Key.shadowCastingMode=pair.Value;restored&=pair.Key.shadowCastingMode==pair.Value;}
            lightingLiningSaved.Clear();
            if(lightingSsrSaved&&lightingSsrCamera)
            {
                lightingSsrCamera.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SSR,lightingSsrValue);
                lightingSsrCamera.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSR]=lightingSsrMask;
                restored&=lightingSsrCamera.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SSR)==lightingSsrValue&&lightingSsrCamera.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSR]==lightingSsrMask;
            }
            lightingSsrSaved=false;lightingSsrCamera=null;return restored;
        }
        Renderer[] ObservedTunnelLining()
        {
            var origin=s.Car.Body.position+Vector3.up*.2f;
            var sun=s.World.Sun;
            return new[]{Vector3.up,sun?-sun.transform.forward:Vector3.up}
                .SelectMany(direction=>Physics.RaycastAll(origin,direction,200,~0,QueryTriggerInteraction.Ignore))
                .Where(hit=>hit.point.y>origin.y&&!hit.transform.IsChildOf(s.Car.transform))
                .Select(hit=>hit.collider.GetComponent<Renderer>())
                .Where(renderer=>renderer&&renderer.name.StartsWith("Tunnel lining",StringComparison.Ordinal))
                .Distinct().Take(16).ToArray();
        }
        JObject LightingRendererObservation(Renderer renderer)
        {
            var materials=new JArray();
            foreach(var material in renderer.sharedMaterials.Take(16))
            {
                if(!material)continue;
                var item=new JObject{["name"]=material.name,["shader"]=material.shader?material.shader.name:null,["renderQueue"]=material.renderQueue,
                    ["keywords"]=new JArray(material.shaderKeywords)};
                foreach(string property in new[]{"_SurfaceType","_Surface","_Metallic","_Smoothness","_CullMode","_CullModeForward","_DoubleSidedEnable","_RefractionModel","_ReceivesSSR","_ReceivesSSRTransparent","_EnableFogOnTransparent","_BlendMode"})
                    if(material.HasProperty(property))item[property]=material.GetFloat(property);
                foreach(string property in new[]{"_BaseColor","_Color","_EmissiveColor"})
                    if(material.HasProperty(property)){var c=material.GetColor(property);item[property]=new JArray(c.r,c.g,c.b,c.a);}
                materials.Add(item);
            }
            return new JObject{["name"]=renderer.name,["entityId"]=renderer.GetEntityId().ToString(),["enabled"]=renderer.enabled,
                ["shadowCastingMode"]=renderer.shadowCastingMode.ToString(),["receiveShadows"]=renderer.receiveShadows,
                ["lightProbeUsage"]=renderer.lightProbeUsage.ToString(),["reflectionProbeUsage"]=renderer.reflectionProbeUsage.ToString(),
                ["layer"]=renderer.gameObject.layer,["renderingLayerMask"]=renderer.renderingLayerMask,["materials"]=materials};
        }
        JObject LightingDiagnosticObservation(Camera camera,Renderer[] lining)
        {
            var lightRows=new JArray();
            foreach(var light in new[]{s.World.Sun,s.World.Moon})
            {
                if(!light)continue;var hd=light.GetComponent<HDAdditionalLightData>();
                var row=new JObject{["name"]=light.name,["enabled"]=light.enabled,["intensity"]=light.intensity,["shadows"]=light.shadows.ToString(),
                    ["cullingMask"]=light.cullingMask,["renderingLayerMask"]=light.renderingLayerMask,["directionToLight"]=V(-light.transform.forward),["hdDataPresent"]=hd!=null};
                if(hd){row["affectSpecular"]=hd.affectSpecular;row["shadowDimmer"]=hd.shadowDimmer;row["lightLayers"]=hd.lightlayersMask.ToString();row["linkShadowLayers"]=hd.linkShadowLayers;}
                lightRows.Add(row);
            }
            var hdCamera=HDCamera.GetOrCreate(camera);var fog=hdCamera.volumeStack.GetComponent<Fog>();
            return new JObject{["qaTransparentBakedGiFlag"]=Shader.GetGlobalFloat(TransparentBakedGiFlag),["effectiveFogEnabled"]=fog.enabled.value,["effectiveVolumetricFogEnabled"]=fog.enableVolumetricFog.value,
                ["effectiveFogColorMode"]=fog.colorMode.value.ToString(),["effectiveFogMeanFreePath"]=fog.meanFreePath.value,
                ["cameraAtmosphericScattering"]=hdCamera.frameSettings.IsEnabled(FrameSettingsField.AtmosphericScattering),["directionalLights"]=lightRows,["cameraShadowMaps"]=hdCamera.frameSettings.IsEnabled(FrameSettingsField.ShadowMaps),
                ["cameraLightLayers"]=hdCamera.frameSettings.IsEnabled(FrameSettingsField.LightLayers),
                ["cameraCullingMask"]=camera.cullingMask,["effectiveMaxShadowDistance"]=hdCamera.volumeStack.GetComponent<HDShadowSettings>().maxShadowDistance.value,
                ["carRendererLimit"]=128,["carRenderers"]=new JArray(s.Car.GetComponentsInChildren<Renderer>(true).Take(128).Select(LightingRendererObservation)),
                ["observedLiningRenderers"]=new JArray(lining.Select(LightingRendererObservation))};
        }
        void DestroyLightingExperiment()
        {
            RestoreLightingDiagnosticControls();
            // Restore only the camera settings owned by this private experiment,
            // including cancellation, failed coroutine disposal and OnDestroy.
            if(lightingExperimentCameraSaved)
            {
                if(lightingExperimentCamera)
                {
                    lightingExperimentCamera.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SkyReflection,lightingExperimentSkyReflection);
                    lightingExperimentCamera.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection]=lightingExperimentSkyOverride;
                    lightingExperimentCamera.customRenderingSettings=lightingExperimentCustomRendering;
                }
                lightingExperimentCameraSaved=false;lightingExperimentCamera=null;
            }
            // These objects were created only here. Never touch a service profile.
            if(lightingExperimentRoot){lightingExperimentRoot.SetActive(false);Destroy(lightingExperimentRoot);lightingExperimentRoot=null;}
            if(lightingExperimentProfile)
            {
                foreach(var component in lightingExperimentProfile.components)if(component)Destroy(component);
                Destroy(lightingExperimentProfile);lightingExperimentProfile=null;
            }
        }
        JObject CameraLightingObservation(Camera camera)
        {
            var hdCamera=HDCamera.GetOrCreate(camera);var stack=hdCamera.volumeStack;
            var exposure=stack.GetComponent<Exposure>();var indirect=stack.GetComponent<IndirectLightingController>();
            var gi=stack.GetComponent<GlobalIllumination>();var data=camera.GetComponent<HDAdditionalCameraData>();
            return new JObject{["exposureMode"]=exposure.mode.value.ToString(),["fixedEV"]=exposure.fixedExposure.value,
                ["indirectDiffuseLightingMultiplier"]=indirect.indirectDiffuseLightingMultiplier.value,
                ["reflectionLightingMultiplier"]=indirect.reflectionLightingMultiplier.value,
                ["reflectionProbeIntensityMultiplier"]=indirect.reflectionProbeIntensityMultiplier.value,
                ["globalIlluminationRayMiss"]=gi.rayMiss.value.ToString(),["globalIlluminationEnabled"]=gi.enable.value,["globalIlluminationTracing"]=gi.tracing.value.ToString(),
                ["skyReflection"]=hdCamera.frameSettings.IsEnabled(FrameSettingsField.SkyReflection),
                ["ssgiFrameSetting"]=hdCamera.frameSettings.IsEnabled(FrameSettingsField.SSGI),
                ["customSsr"]=data.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SSR),["ssrOverrideMask"]=data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSR],["ssrFrameSetting"]=hdCamera.frameSettings.IsEnabled(FrameSettingsField.SSR),
                ["customRenderingSettings"]=data.customRenderingSettings,["customSkyReflection"]=data.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SkyReflection),
                ["skyReflectionOverrideMask"]=data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection]};
        }
        JArray TunnelShadowObservation()
        {
            var rows=new JArray();var origin=s.Car.Body.position+Vector3.up*.2f;
            var sun=s.World.Sun;var directions=new[]{Vector3.up,sun?-sun.transform.forward:Vector3.up};
            for(int ray=0;ray<directions.Length;ray++)
                foreach(var hit in Physics.RaycastAll(origin,directions[ray],200,~0,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance).Take(16))
                {
                    if(hit.transform.IsChildOf(s.Car.transform))continue;
                    var renderer=hit.collider.GetComponent<Renderer>();var material=renderer?renderer.sharedMaterial:null;
                    var row=new JObject{["ray"]=ray==0?"up":"toward sun",["collider"]=hit.collider.name,["distance"]=hit.distance,["point"]=V(hit.point),
                        ["normal"]=V(hit.normal),["normalDotTowardLight"]=Vector3.Dot(hit.normal,directions[ray]),
                        ["renderer"]=renderer?renderer.name:null,["shadowCastingMode"]=renderer?renderer.shadowCastingMode.ToString():null,
                        ["receiveShadows"]=renderer&&renderer.receiveShadows,["shader"]=material&&material.shader?material.shader.name:null};
                    foreach(string property in new[]{"_CullMode","_CullModeForward","_DoubleSidedEnable"})
                        if(material&&material.HasProperty(property))row[property]=material.GetFloat(property);
                    rows.Add(row);
                }
            return rows;
        }
        IEnumerator TunnelLightingExperiment(JObject baselineImage,TunnelLightingController lights,GeoRoad road,float station)
        {
            Require(GameGraphics.HighDefinition&&mode=="tunnel"&&LightingExperimentRequested,"Private lighting experiment scope violation");
            Require(baselineImage!=null,"Lighting experiment baseline screenshot missing");
            var camera=Camera.main;Require(camera&&camera.isActiveAndEnabled,"Actual main camera required");
            var data=camera.GetComponent<HDAdditionalCameraData>();Require(data,"Actual HDRP camera data required");
            var anchor=data.volumeAnchorOverride?data.volumeAnchorOverride:camera.transform;
            var carPosition=s.Car.Body.position;var carRotation=s.Car.Body.rotation;
            var cameraPosition=camera.transform.position;var cameraRotation=camera.transform.rotation;
            float hour=s.Conditions.Hour;
            var lining=ObservedTunnelLining();
            bool IsTransparent(Material material)=>material&&material.HasProperty("_SurfaceType")&&material.GetFloat("_SurfaceType")>.5f;
            var transparentRenderers=s.Car.GetComponentsInChildren<Renderer>(true).Where(renderer=>renderer.sharedMaterials.Any(IsTransparent)).ToArray();
            Require(transparentRenderers.Length<=128,"Private transparent diagnostic renderer bound exceeded");
            var transparentMaterials=transparentRenderers.SelectMany(renderer=>renderer.sharedMaterials).Where(IsTransparent).Distinct().ToArray();
            Require(transparentMaterials.Length<=128,"Private transparent diagnostic material bound exceeded");
            Require(Mathf.Abs(Shader.GetGlobalFloat(TransparentBakedGiFlag))<.0001f,"Private transparent baked-GI diagnostic requires neutral initial global flag");
            var variantLabels=new[]{"A-EV14","B-EV8p5-indirect0p025","C-EV10p5","D-EV6p5-indirect0p025","E-parameterized","F-targeted-sky","G-targeted-probes","H-no-sun-specular","I-no-SSR","J-two-sided-lining","K-transparent-fog-off","L-transparent-ambient-probe-off","M-transparent-baked-GI-off"};
            string variantFilter=Arg("-earthUnscriptedBeta33LightingVariants","");
            if(!string.IsNullOrWhiteSpace(variantFilter))
            {
                var selected=variantFilter.Split(',').Select(value=>value.Trim()).ToArray();
                Require(selected.Length>=1&&selected.Length<=4&&selected.Distinct().Count()==selected.Length&&selected.All(value=>value=="G"||value=="K"||value=="L"||value=="M"),"Private lighting variant filter allows only G,K,L,M without duplicates");
                variantLabels=variantLabels.Where(label=>selected.Contains(label.Substring(0,1))).ToArray();
            }
            var rows=new JArray();var report=new JObject{["schema"]=1,["privateQAOnly"]=true,["graphics"]=GameGraphics.Name,
                ["road"]=road.id,["layer"]=road.layer,["station"]=station,["hour"]=hour,["baselineImage"]=baselineImage,
                ["overheadPhysicalAndRendererObservations"]=TunnelShadowObservation(),
                ["installedHdrpPackage"]="com.unity.render-pipelines.high-definition@5fb7d0af6820",
                ["scope"]="Private QA camera-anchor Volume, saved camera bits, temporary directional specular and observed lining shadow controls; all restored",
                ["targetedSkyLimitation"]="GI rayMiss=None removes reflection-probe and sky miss fallback but preserves valid local screen-space hits. It does not control APV fallback; no universal APV claim is made. SkyReflection=false gates sky IBL specular only; local SSR remains inherited except explicit I diagnostic. G-J retain ReflectionProbes diffuse fallback.",
                ["broadIndirectVariants"]="A-E retained as raw comparisons; broad reflectionLightingMultiplier suppression also reduces local wet SSR and is not a production candidate",
                ["baselineSettleSeconds"]=3,["openRoadSettleSeconds"]=2.5,
                ["requestedVariantFilter"]=variantFilter,["transparentRendererCount"]=transparentRenderers.Length,["transparentMaterialCount"]=transparentMaterials.Length,
                ["transparentProbeDiagnosticLimitation"]="Renderer.lightProbeUsage Off tests probe selection only; it does not prove removal of ambient SH or APV fallback",
                ["transparentBakedGiDiagnosticScope"]="M sets a saved global QA uniform for Shared Lit transparent surfaces only; non-car Shared Lit transparents may also respond. Readback proves the uniform, image comparison assesses the effect. Later APV/lightloop replacement is outside this shader hook",["variants"]=rows,["complete"]=false,["visualReviewRequired"]=true};
            JObject Observe(string label,JObject image)
            {
                var row=new JObject{["label"]=label,["image"]=image,["effectiveCameraStack"]=CameraLightingObservation(camera),["diagnosticState"]=LightingDiagnosticObservation(camera,lining),
                    ["hour"]=s.Conditions.Hour,["daylight"]=s.Conditions.Daylight,["activeLights"]=lights.ActiveLights,
                    ["sunIntensity"]=s.World.Sun?s.World.Sun.intensity:0,["moonIntensity"]=s.World.Moon?s.World.Moon.intensity:0,
                    ["position"]=V(s.Car.Body.position),["cameraPosition"]=V(camera.transform.position),
                    ["carPositionDelta"]=Vector3.Distance(carPosition,s.Car.Body.position),["carRotationDeltaDegrees"]=Quaternion.Angle(carRotation,s.Car.Body.rotation),
                    ["cameraPositionDelta"]=Vector3.Distance(cameraPosition,camera.transform.position),["cameraRotationDeltaDegrees"]=Quaternion.Angle(cameraRotation,camera.transform.rotation),
                    ["groundedWheels"]=new JArray(s.Car.WheelGrounded),["contactSurfaces"]=new JArray(s.Car.ContactSurfaceNames),["physicsKinematic"]=s.Car.Body.isKinematic};
                row["sameSupportedPoseAndTime"]=Vector3.Distance(carPosition,s.Car.Body.position)<.1f&&Quaternion.Angle(carRotation,s.Car.Body.rotation)<.5f&&
                    Vector3.Distance(cameraPosition,camera.transform.position)<.25f&&Quaternion.Angle(cameraRotation,camera.transform.rotation)<.5f&&Mathf.Abs(hour-s.Conditions.Hour)<.0001f&&
                    s.Car.WheelGrounded.Count(x=>x)==4&&s.Car.ContactSurfaceNames.All(x=>x=="Road asphalt");
                rows.Add(row);Write("beta33-HD-tunnel-lighting-experiment.json",report);return row;
            }
            void CheckCameraIsolation()
            {
                Require(Camera.main==camera&&anchor&&(data.volumeAnchorOverride?data.volumeAnchorOverride:camera.transform)==anchor,"Experiment camera or volume anchor changed");
                // A tiny local volume can affect only this anchor. Refuse rather
                // than modifying masks on any camera or production service.
                foreach(var other in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                {
                    if(other==camera||!other.isActiveAndEnabled)continue;
                    var otherData=other.GetComponent<HDAdditionalCameraData>();
                    if(otherData&&(otherData.volumeLayerMask.value&(1<<2))==0)continue;
                    var otherAnchor=otherData&&otherData.volumeAnchorOverride?otherData.volumeAnchorOverride:other.transform;
                    Require(Vector3.Distance(otherAnchor.position,anchor.position)>.05f,"Another active camera shares experiment anchor");
                }
                Require((data.volumeLayerMask.value&(1<<2))!=0,"Main camera excludes private volume layer");
            }
            var baseline=Observe("baseline",baselineImage);var baselineStack=(JObject)baseline["effectiveCameraStack"];CheckCameraIsolation();
            try
            {
                lightingExperimentRoot=new GameObject("Disposable Beta33 camera lighting experiment");lightingExperimentRoot.layer=2;
                lightingExperimentRoot.transform.SetParent(anchor,false);
                // Trigger on Ignore Raycast, with no Rigidbody: volume lookup
                // only, never an obstacle or physical support fixture.
                var bounds=lightingExperimentRoot.AddComponent<SphereCollider>();bounds.isTrigger=true;bounds.radius=.01f;
                Require(!bounds.attachedRigidbody,"Experiment trigger must not attach to a vehicle Rigidbody");
                var volume=lightingExperimentRoot.AddComponent<Volume>();volume.isGlobal=false;volume.blendDistance=0;volume.weight=1;
                volume.priority=FindObjectsByType<Volume>(FindObjectsSortMode.None).Where(v=>v!=volume).Select(v=>v.priority).DefaultIfEmpty(50).Max()+100;
                lightingExperimentProfile=ScriptableObject.CreateInstance<VolumeProfile>();volume.sharedProfile=lightingExperimentProfile;volume.UpdateColliders();
                var exposure=lightingExperimentProfile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);
                var indirect=lightingExperimentProfile.Add<IndirectLightingController>();indirect.active=false;
                var gi=lightingExperimentProfile.Add<GlobalIllumination>();gi.active=false;
                float extraEV=float.Parse(Arg("-earthUnscriptedBeta33LightingExtraEV","4"),System.Globalization.CultureInfo.InvariantCulture);
                float extraIndirect=float.Parse(Arg("-earthUnscriptedBeta33LightingExtraIndirect","0.001"),System.Globalization.CultureInfo.InvariantCulture);
                Require(!float.IsNaN(extraEV)&&!float.IsInfinity(extraEV)&&extraEV>=0&&extraEV<=18&&
                    !float.IsNaN(extraIndirect)&&!float.IsInfinity(extraIndirect)&&extraIndirect>=0&&extraIndirect<=1,"Invalid bounded private lighting comparison parameters");
                foreach(var label in variantLabels)
                {
                    RestoreLightingDiagnosticControls();
                    bool fogOff=label.StartsWith("K",StringComparison.Ordinal),probeOff=label.StartsWith("L",StringComparison.Ordinal),bakedGiOff=label.StartsWith("M",StringComparison.Ordinal);
                    bool probesOnly=fogOff||probeOff||bakedGiOff||label.StartsWith("G",StringComparison.Ordinal)||label.StartsWith("H",StringComparison.Ordinal)||label.StartsWith("I",StringComparison.Ordinal)||label.StartsWith("J",StringComparison.Ordinal);
                    bool targetedSky=probesOnly||label.StartsWith("F",StringComparison.Ordinal);
                    bool noSunSpecular=label.StartsWith("H",StringComparison.Ordinal),noSsr=label.StartsWith("I",StringComparison.Ordinal),twoSided=label.StartsWith("J",StringComparison.Ordinal);
                    bool parameterized=label.StartsWith("E",StringComparison.Ordinal),combined=label.StartsWith("D",StringComparison.Ordinal);
                    bool lowIndirect=parameterized||combined||label.StartsWith("B",StringComparison.Ordinal);
                    float ev=parameterized||targetedSky?extraEV:combined?6.5f:lowIndirect?8.5f:label.StartsWith("A",StringComparison.Ordinal)?14:10.5f;
                    float indirectMultiplier=parameterized?extraIndirect:.025f;
                    exposure.fixedExposure.Override(ev);indirect.active=lowIndirect;gi.active=targetedSky;
                    if(targetedSky)
                    {
                        Require(Mathf.Abs((float)baselineStack["indirectDiffuseLightingMultiplier"]-1)<.0001f&&Mathf.Abs((float)baselineStack["reflectionLightingMultiplier"]-1)<.0001f,"Targeted sky comparison requires ordinary inherited indirect multipliers of one");
                        if(!lightingExperimentCameraSaved)
                        {
                            lightingExperimentCamera=data;lightingExperimentCustomRendering=data.customRenderingSettings;
                            lightingExperimentSkyReflection=data.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SkyReflection);
                            lightingExperimentSkyOverride=data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection];
                            lightingExperimentCameraSaved=true;
                        }
                        gi.rayMiss.Override(probesOnly?RayMarchingFallbackHierarchy.ReflectionProbes:RayMarchingFallbackHierarchy.None);
                        data.customRenderingSettings=true;
                        data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SkyReflection,false);
                        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection]=true;
                    }
                    if(bakedGiOff)
                    {
                        Require(transparentMaterials.Length>0,"No actual car transparent materials for baked-GI diagnostic");
                        lightingBakedGiValue=Shader.GetGlobalFloat(TransparentBakedGiFlag);lightingBakedGiSaved=true;Shader.SetGlobalFloat(TransparentBakedGiFlag,1);
                    }
                    if(fogOff)
                    {
                        Require(transparentMaterials.Length>0,"No actual car transparent materials for fog diagnostic");
                        foreach(var material in transparentMaterials)
                        {
                            bool has=material.HasProperty("_EnableFogOnTransparent");
                            lightingFogSaved.Add(material,(has,has?material.GetFloat("_EnableFogOnTransparent"):0,material.IsKeywordEnabled("_ENABLE_FOG_ON_TRANSPARENT")));
                            if(has)material.SetFloat("_EnableFogOnTransparent",0);material.DisableKeyword("_ENABLE_FOG_ON_TRANSPARENT");
                        }
                    }
                    if(probeOff)
                    {
                        Require(transparentRenderers.Length>0,"No actual car transparent renderers for probe diagnostic");
                        foreach(var renderer in transparentRenderers){lightingProbeSaved.Add(renderer,(renderer.lightProbeUsage,renderer.reflectionProbeUsage));renderer.lightProbeUsage=LightProbeUsage.Off;}
                    }
                    if(noSunSpecular)foreach(var light in new[]{s.World.Sun,s.World.Moon})
                    {
                        if(!light)continue;var hd=light.GetComponent<HDAdditionalLightData>();Require(hd,"Directional diagnostic requires existing HD light data");
                        if(!lightingSpecularSaved.ContainsKey(hd))lightingSpecularSaved.Add(hd,hd.affectSpecular);hd.affectSpecular=false;
                    }
                    if(noSsr)
                    {
                        lightingSsrCamera=data;lightingSsrValue=data.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SSR);
                        lightingSsrMask=data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSR];lightingSsrSaved=true;
                        data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SSR,false);data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSR]=true;
                    }
                    if(twoSided)
                    {
                        Require(lining.Length>0,"No actual overhead fitted tunnel lining observed for two-sided diagnostic");
                        foreach(var renderer in lining){Require(renderer,"Observed tunnel lining disappeared");lightingLiningSaved.Add(renderer,renderer.shadowCastingMode);renderer.shadowCastingMode=ShadowCastingMode.TwoSided;}
                    }
                    // Installed HDRP exposes a global reflection multiplier and
                    // a separate probe multiplier. Leave probe intensity inherited
                    // to avoid compounding the reflection reduction on probes.
                    indirect.indirectDiffuseLightingMultiplier.Override(indirectMultiplier);indirect.reflectionLightingMultiplier.Override(indirectMultiplier);
                    Progress("tunnel-lighting-"+label);double settle=Time.realtimeSinceStartupAsDouble+1.5;
                    while(Time.realtimeSinceStartupAsDouble<settle){Guard();CheckCameraIsolation();yield return null;}
                    yield return new WaitForEndOfFrame();CheckCameraIsolation();
                    var row=Observe(label,Capture("tunnel-lighting-"+label,true));row["requestedEV"]=ev;row["indirectOverrideEnabled"]=lowIndirect;row["requestedIndirectMultiplier"]=lowIndirect?(JToken)indirectMultiplier:JValue.CreateNull();row["settleSeconds"]=1.5;row["targetedSky"]=targetedSky;
                    row["ownedVolumePriority"]=volume.priority;row["ownedVolumeIsGlobal"]=volume.isGlobal;
                    var effective=(JObject)row["effectiveCameraStack"];
                    bool applied=row["image"] is JObject&&(string)effective["exposureMode"]==ExposureMode.Fixed.ToString()&&Mathf.Abs((float)effective["fixedEV"]-ev)<.01f&&
                        Mathf.Abs((float)effective["indirectDiffuseLightingMultiplier"]-(lowIndirect?indirectMultiplier:(float)baselineStack["indirectDiffuseLightingMultiplier"]))<.0001f&&
                        Mathf.Abs((float)effective["reflectionLightingMultiplier"]-(lowIndirect?indirectMultiplier:(float)baselineStack["reflectionLightingMultiplier"]))<.0001f&&
                        Mathf.Abs((float)effective["reflectionProbeIntensityMultiplier"]-(float)baselineStack["reflectionProbeIntensityMultiplier"])<.0001f;
                    bool targetedApplied=!targetedSky||
                        (string)effective["globalIlluminationRayMiss"]==(probesOnly?RayMarchingFallbackHierarchy.ReflectionProbes:RayMarchingFallbackHierarchy.None).ToString()&&!(bool)effective["skyReflection"]&&
                        (bool)effective["customRenderingSettings"]&&!(bool)effective["customSkyReflection"]&&(bool)effective["skyReflectionOverrideMask"]&&
                        (bool)effective["ssgiFrameSetting"]==(bool)baselineStack["ssgiFrameSetting"]&&(bool)effective["ssrFrameSetting"]==(!noSsr&&(bool)baselineStack["ssrFrameSetting"])&&
                        (bool)effective["globalIlluminationEnabled"]==(bool)baselineStack["globalIlluminationEnabled"]&&
                        (string)effective["globalIlluminationTracing"]==(string)baselineStack["globalIlluminationTracing"];
                    bool diagnosticApplied=(!bakedGiOff||lightingBakedGiSaved&&Mathf.Abs(Shader.GetGlobalFloat(TransparentBakedGiFlag)-1)<.0001f)&&
                        (!fogOff||lightingFogSaved.Count==transparentMaterials.Length&&lightingFogSaved.Keys.All(material=>material&&!material.IsKeywordEnabled("_ENABLE_FOG_ON_TRANSPARENT")&&(!material.HasProperty("_EnableFogOnTransparent")||material.GetFloat("_EnableFogOnTransparent")==0)))&&
                        (!probeOff||lightingProbeSaved.Count==transparentRenderers.Length&&lightingProbeSaved.All(pair=>pair.Key&&pair.Key.lightProbeUsage==LightProbeUsage.Off&&pair.Key.reflectionProbeUsage==pair.Value.reflectionProbe))&&
                        (!noSunSpecular||lightingSpecularSaved.Count>0&&lightingSpecularSaved.Keys.All(light=>light&&!light.affectSpecular))&&
                        (!noSsr||!data.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SSR)&&data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSR])&&
                        (!twoSided||lightingLiningSaved.Count==lining.Length&&lining.All(renderer=>renderer&&renderer.shadowCastingMode==ShadowCastingMode.TwoSided));
                    row["diagnosticControlObserved"]=diagnosticApplied;row["requestedControl"]=bakedGiOff?"QA uniform suppresses shared-lit transparent baked GI; direct/specular/emission inherited":fogOff?"actual car transparent material fog disabled":probeOff?"actual car transparent renderer lightProbeUsage Off; reflectionProbeUsage inherited":noSunSpecular?"directional specular disabled":noSsr?"camera SSR disabled":twoSided?"observed fitted lining casts two-sided":"none";
                    applied=applied&&targetedApplied&&diagnosticApplied;row["targetedSkySettingsObserved"]=targetedSky?(JToken)targetedApplied:JValue.CreateNull();
                    row["requestedOverridesObserved"]=applied;Write("beta33-HD-tunnel-lighting-experiment.json",report);
                    Require(applied,"Experiment volume or diagnostic control did not reach observed state");
                    bool controlsRestored=RestoreLightingDiagnosticControls();
                    row["diagnosticControlsRestoredImmediately"]=controlsRestored;
                    Require(controlsRestored,"Private diagnostic controls failed immediate restoration");
                    Write("beta33-HD-tunnel-lighting-experiment.json",report);
                }
                report["complete"]=true;report["allSameSupportedPoseAndTime"]=rows.All(r=>(bool)r["sameSupportedPoseAndTime"]);
                Write("beta33-HD-tunnel-lighting-experiment.json",report);
                Require((bool)report["allSameSupportedPoseAndTime"],"Lighting comparison pose/time/support moved beyond recorded tolerance");
            }
            finally
            {
                DestroyLightingExperiment();report["ownedVolumeCleanupRequested"]=true;
                Write("beta33-HD-tunnel-lighting-experiment.json",report);
            }
            // Observe ordinary blending before the daylight fixture.
            double restoreUntil=Time.realtimeSinceStartupAsDouble+2.5;
            while(Time.realtimeSinceStartupAsDouble<restoreUntil){Guard();yield return null;}
            yield return new WaitForEndOfFrame();var restored=CameraLightingObservation(camera);report["restoredCameraStack"]=restored;report["ownedVolumeDestroyed"]=!lightingExperimentRoot;
            bool restoredOwnedSettings=(bool)restored["customRenderingSettings"]==lightingExperimentCustomRendering&&
                (bool)restored["customSkyReflection"]==lightingExperimentSkyReflection&&(bool)restored["skyReflectionOverrideMask"]==lightingExperimentSkyOverride&&
                (bool)restored["skyReflection"]==(bool)baselineStack["skyReflection"]&&
                (string)restored["globalIlluminationRayMiss"]==(string)baselineStack["globalIlluminationRayMiss"];
            report["savedOwnedCameraSettingsRestored"]=restoredOwnedSettings;report["restorationSettleSeconds"]=2.5;
            Write("beta33-HD-tunnel-lighting-experiment.json",report);
            Require(restoredOwnedSettings,"Private lighting experiment did not restore saved camera settings and inherited GI fallback");
            cases.Add(new JObject{["scenario"]="private HD tunnel lighting comparison",["passed"]=true,["report"]="beta33-HD-tunnel-lighting-experiment.json",["visualReviewRequired"]=true});
        }
        IEnumerator Map()
        {
            var ui=FindFirstObjectByType<DrivingUI>();Require(ui,"Driving UI missing");s.Car.StartLocked=false;s.Car.NetworkDriven=false;
            ui.ShowNavigationMap();var nav=ui.Navigation;Require(nav.IsOpen,"Real DrivingNavigation.OpenMap failed");
            var history=new JArray();float min=nav.ViewSpan,max=nav.ViewSpan;bool route=false,closed=false,arrival=false;NavigationRoute observed=null;
            string lastCaptureState=null;int stateCaptures=0;
            double began=Time.realtimeSinceStartupAsDouble,next=began;float seconds=120;float.TryParse(Arg("-earthUnscriptedBeta33MapSeconds","120"),out seconds);seconds=Mathf.Clamp(seconds,20,300);
            Progress("map-ui-window");yield return new WaitForEndOfFrame();Capture("map-open");
            // Coordinator uses real native UI clicks/keys. No reflection or direct
            // navigation mutations stand in for UI zoom, route choice or arrival.
            while(Time.realtimeSinceStartupAsDouble-began<seconds)
            {
                Guard();min=Mathf.Min(min,nav.ViewSpan);max=Mathf.Max(max,nav.ViewSpan);route|=nav.Preview!=null||nav.Current!=null;
                if(nav.Current!=null)observed=nav.Current;if(!nav.IsOpen)closed=true;
                if(observed!=null&&closed&&nav.Current==null&&DrivingNavigation.HasArrived(observed,s.Car.Body.position,s.Car.RoadSupportHeight))arrival=true;
                if(Time.realtimeSinceStartupAsDouble>=next){next+=1;history.Add(new JObject{["elapsed"]=Time.realtimeSinceStartupAsDouble-began,["open"]=nav.IsOpen,["span"]=nav.ViewSpan,["centre"]=new JArray(nav.ViewCentre.x,nav.ViewCentre.y),["previewPoints"]=nav.Preview?.points.Length??0,["routePoints"]=nav.Current?.points.Length??0,["position"]=V(s.Car.Body.position),["arrivalObserved"]=arrival});Write("beta33-map-observations.json",history);Progress("map-ui-window");
                    // Preserve actual UI transitions for coordinator visual review,
                    // bounded independently of the observation-window duration.
                    string captureState=nav.IsOpen+"/"+nav.ViewSpan+"/"+(nav.Preview?.points.Length??0)+"/"+(nav.Current?.points.Length??0);
                    if(captureState!=lastCaptureState&&stateCaptures<24){lastCaptureState=captureState;yield return new WaitForEndOfFrame();Capture("map-state-"+(stateCaptures++));}
                }
                yield return null;
            }
            cases.Add(new JObject{["scenario"]="real map UI observation window",["passed"]=false,["durationSeconds"]=seconds,["zoomInObserved"]=min<4000,["zoomOutObserved"]=max>4000,["overviewObserved"]=max>=DrivingNavigation.OverviewSpan,["routeStateObserved"]=route,["closedObserved"]=closed,["arrivalObserved"]=arrival,["visualReviewRequired"]=true,["notVerified"]="Coordinator must review actual clicks, marker and route-line rendering; state observations alone do not qualify UI acceptance"});
            qualified=false;yield return new WaitForEndOfFrame();Capture("map-window-end");Progress("map-ui-window-complete");
        }
    }
}
