using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    // Opt-in native observation only. Never writes car/physics transforms, time,
    // readiness, DriverInput fields, steering accumulators or live career files.
    public sealed class BetaSteeringAlignmentVerification : MonoBehaviour
    {
        // Bounded modest command, above the normal InputSystem + DriverInput deadzones.
        public const float ProofStick=.35f;
        public const string Flag="-earthUnscriptedSteeringAlignmentProof";
        public static bool Requested=>Environment.GetCommandLineArgs().Any(a=>a.StartsWith(Flag,StringComparison.Ordinal));
        public static void ValidateArguments(string[] args)
        {
            if(!args.Any(a=>a.StartsWith(Flag,StringComparison.Ordinal)))return;
            int index=Array.IndexOf(args,Flag);
            if(index<0||args.Count(a=>a.StartsWith(Flag,StringComparison.Ordinal))!=1||index+1>=args.Length||
               (args[index+1]!="brook"&&args[index+1]!="matrix"))
                throw new ArgumentException(Flag+" requires exactly one explicit brook or matrix mode");
            foreach(string name in new[]{"-earthUnscriptedBetaSmokeStart","-earthUnscriptedBetaCoastSeed","-earthUnscriptedInternationalCache"})
                if(args.Count(a=>a==name)>1)throw new ArgumentException("Duplicate steering proof argument: "+name);
            foreach(string name in new[]{"-earthUnscriptedBetaSmokeStart","-earthUnscriptedBetaCoastSeed","-earthUnscriptedInternationalCache"})
            {
                int at=Array.IndexOf(args,name);if(at<0)continue;int values=name=="-earthUnscriptedBetaSmokeStart"?2:1;
                if(at+values>=args.Length||Enumerable.Range(1,values).Any(offset=>string.IsNullOrWhiteSpace(args[at+offset])||args[at+offset].StartsWith("-earth",StringComparison.Ordinal)))
                    throw new ArgumentException("Missing steering proof argument value: "+name);
                if(values==2)for(int offset=1;offset<=2;offset++)
                {
                    if(!float.TryParse(args[at+offset],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float n)||float.IsNaN(n)||float.IsInfinity(n)||Math.Abs(n)>1000000)
                        throw new ArgumentException("Invalid steering proof starting coordinate");
                }
            }
            int smoke=Array.IndexOf(args,"-earthUnscriptedBetaSmoke");
            if(!SinglePlayerBeta.Enabled||BenchmarkDrives.Active||smoke<0||args.Count(a=>a=="-earthUnscriptedBetaSmoke")!=1||
               smoke+1>=args.Length||!Guid.TryParseExact(args[smoke+1],"N",out _))
                throw new ArgumentException("Steering proof requires a fresh isolated BetaSmoke nonce, never a benchmark");
            // Every proof owns one private profile; sharing/reusing another proof's
            // career is explicitly refused. Other acceptance drivers cannot race it.
            if(args.Any(a=>a=="-earthUnscriptedSharedProfile"||
               (a.StartsWith("-earthUnscripted",StringComparison.Ordinal)&&a!=Flag&&a!="-earthUnscriptedBetaSmoke"&&
                a!="-earthUnscriptedBetaSmokeStart"&&a!="-earthUnscriptedBetaCoastSeed"&&a!="-earthUnscriptedInternationalCache")))
                throw new ArgumentException("Steering proof received a conflicting/unknown Earth Unscripted flag");
        }
        GameSession s;Gamepad pad;Transform shaft;Vector3 axis,sourceAxis,sourcePosition;
        readonly List<ObservedMember> wheelMembers=new List<ObservedMember>();
        sealed class ObservedMember
        {
            public Transform transform;public string path;public Quaternion rest;public Vector3 position,scale,rake;public bool restObserved;
        }
        Quaternion neutral;GarageState oldGarage;bool oldWheel;float oldVolume;bool profileChanged;bool finished;
        InputSettings.BackgroundBehavior oldBackground;
        readonly List<InputDevice> disabled=new List<InputDevice>();
        readonly JArray checks=new JArray(),samples=new JArray(),errors=new JArray(),models=new JArray();
        readonly List<OwnedCar> fixtures=new List<OwnedCar>();
        string sourceHash,mode;double began;float heldSteer,heldGas,heldBrake=1;bool heldHand=true;
        string Output=>SinglePlayerBeta.VerificationOutput;
        void Awake(){began=Time.realtimeSinceStartupAsDouble;Application.logMessageReceived+=Log;}
        void Log(string message,string stack,LogType type)
        {if((type==LogType.Error||type==LogType.Exception||type==LogType.Assert)&&errors.Count<32)errors.Add(message+"\n"+stack);}
        void Update()
        {
            if(!finished&&Time.realtimeSinceStartupAsDouble-began>900)
            {Cleanup();WriteResult("Global 900 second realtime cap exceeded");Application.Quit(1);}
        }
        void Check(bool ok,string message)
        {
            File.WriteAllText(Path.Combine(Output,"steering-progress.json"),new JObject{["check"]=message,["passed"]=ok,["elapsed"]=Time.realtimeSinceStartupAsDouble-began}.ToString());
            if(!ok)throw new InvalidOperationException(message);checks.Add(message);
        }
        static bool Same(string a,string b)=>Path.GetFullPath(a).TrimEnd('/','\\')==Path.GetFullPath(b).TrimEnd('/','\\');
        void Guard()
        {
            ValidateArguments(Environment.GetCommandLineArgs());
            var args=Environment.GetCommandLineArgs();string nonce=Guid.ParseExact(args[Array.IndexOf(args,"-earthUnscriptedBetaSmoke")+1],"N").ToString("N");
            string expected=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+nonce);
            if(!SinglePlayerBeta.OwnsSession||Output==null||!Same(Output,expected)||
               !Same(SinglePlayerBeta.DataRoot,Path.Combine(expected,"BetaData"))||
               !Same(PlayerProfile.StorageOverride,Path.Combine(expected,"BetaData","beta-save.json"))||
               !Same(CareerStorage.Folder,PlayerProfile.StorageOverride+".careers")||
               !(Same(SinglePlayerBeta.WorldCacheRoot,Path.Combine(expected,"AutomaticWorldCache"))||
                 WorldCachePaths.IsPrivateRoot(SinglePlayerBeta.WorldCacheRoot,Path.GetTempPath())))
                throw new InvalidOperationException("Steering proof refused non-owned/private profile, career or cache paths");
            foreach(string path in new[]{Output,SinglePlayerBeta.DataRoot,PlayerProfile.StorageOverride,CareerStorage.Folder,SinglePlayerBeta.WorldCacheRoot})
                if((File.Exists(path)||Directory.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidOperationException("Disposable steering proof path must not be a symbolic link: "+path);
        }
        IEnumerator Start()
        {
            string failure=null;var stack=new Stack<IEnumerator>();stack.Push(Exercise());
            while(stack.Count>0)
            {
                bool more=false;object current=null;
                try{more=stack.Peek().MoveNext();if(more)current=stack.Peek().Current;}catch(Exception e){failure=e.ToString();}
                if(failure!=null)break;if(!more){stack.Pop();continue;}
                if(current is IEnumerator nested){stack.Push(nested);continue;}yield return current;
            }
            Cleanup();WriteResult(failure);Application.Quit(failure==null&&errors.Count==0?0:1);
        }
        void WriteResult(string failure)
        {
            if(finished)return;finished=true;
            if(Output==null)return;
            File.WriteAllText(Path.Combine(Output,"steering-result.json"),new JObject{
                ["passed"]=failure==null&&errors.Count==0,["failure"]=failure,["mode"]=mode,["checks"]=checks,["samples"]=samples,
                ["models"]=models,["runtimeErrors"]=errors,["elapsedSeconds"]=Time.realtimeSinceStartupAsDouble-began,
                ["version"]=Application.version,["scope"]="Native virtual gamepad through active DriverInput.Update and elapsed production updates. Brook actual bilateral mesh neutral oracle; supplemental models only return to their observed source rest/rake. No physical controller feel claim."}.ToString());
        }
        void Cleanup()
        {
            if(pad!=null&&pad.added){InputSystem.QueueStateEvent(pad,new GamepadState());InputSystem.RemoveDevice(pad);pad=null;}
            foreach(var device in disabled)if(device.added)InputSystem.EnableDevice(device);disabled.Clear();
            if(profileChanged&&s)
            {
                s.Profile.wheelEnabled=oldWheel;s.Profile.volume=oldVolume;s.Profile.garage=oldGarage;profileChanged=false;
                // The proof profile alone has already passed Guard. Remove all
                // fixture IDs from its persisted garage as well as memory.
                if(!s.Profile.Save())errors.Add("Could not restore disposable profile after steering proof");
            }
            InputSystem.settings.backgroundBehavior=oldBackground;
        }
        void OnDestroy(){Application.logMessageReceived-=Log;Cleanup();}
        int traceCount;
        void Trace()
        {
            if(!s||!shaft)return;
            if(++traceCount>24000)throw new InvalidOperationException("Observation trace capped at 24000 frames");
            File.AppendAllText(Path.Combine(Output,"steering-elapsed.jsonl"),new JObject{
                ["realtime"]=Time.realtimeSinceStartupAsDouble,["timeScale"]=Time.timeScale,["input"]=s.Input.Steer,["commandStick"]=heldSteer,["rawStick"]=pad.leftStick.x.ReadUnprocessedValue(),
                ["processedStick"]=pad.leftStick.x.ReadValue(),["expectedProcessedStick"]=ExpectedProcessedStick(heldSteer),["expectedDriverSteer"]=ExpectedDriverSteer(heldSteer),
                ["defaultDeadzoneMin"]=InputSystem.settings.defaultDeadzoneMin,["defaultDeadzoneMax"]=InputSystem.settings.defaultDeadzoneMax,["actualSteering"]=s.Car.Steering,
                ["localWheelRotation"]=Q(shaft.localRotation),["animatedMembers"]=MemberTelemetry(),["speed"]=s.Car.AbsoluteSpeed,["position"]=V(s.Car.Body.position),
                ["damage"]=s.Car.Damage,["support"]=new JArray(s.Car.WheelGrounded)}.ToString(Newtonsoft.Json.Formatting.None)+"\n");
        }
        void Controls(float steer=0,float gas=0,float brake=1,bool hand=true)
        {
            heldSteer=steer;heldGas=gas;heldBrake=brake;heldHand=hand;
            var state=new GamepadState{leftStick=new Vector2(steer,0),rightTrigger=gas,leftTrigger=brake};
            if(hand)state=state.WithButton(GamepadButton.South);
            pad.MakeCurrent();InputSystem.QueueStateEvent(pad,state);
        }
        // StickControl.x has axisDeadzone; ReadValue is processed, not the queued command.
        // Observe each stage independently without changing processors or production input.
        static float ExpectedProcessedStick(float raw)
        {
            float min=InputSystem.settings.defaultDeadzoneMin,max=InputSystem.settings.defaultDeadzoneMax;
            float magnitude=Mathf.Abs(raw);
            return magnitude<=min?0:magnitude>=max?Mathf.Sign(raw):Mathf.Sign(raw)*(magnitude-min)/(max-min);
        }
        static float ExpectedDriverSteer(float raw)
        {
            float processed=ExpectedProcessedStick(raw);
            float mapped=Mathf.Abs(processed)<=.12f?0:Mathf.Sign(processed)*(Mathf.Abs(processed)-.12f)/.88f;
            return Mathf.Abs(mapped)>.01f?mapped:0; // Ordinary DriverInput pad override threshold.
        }
        void ObserveInput()
        {
            Check(s.Input.enabled&&s.Car.Input==s.Input&&!s.Car.NetworkDriven&&!s.Car.Replica&&!s.Car.StartLocked&&!s.Car.StreamingBrake,
                "Active ordinary DriverInput and unlocked local vehicle");
            Check(!s.Menu&&Mathf.Abs(s.Input.Steer)<=1&&Gamepad.current==pad&&!s.Profile.wheelEnabled&&
                !InputSystem.devices.Any(d=>d!=pad&&d.enabled&&(d is Gamepad||d is Keyboard||d is Mouse)),"No competing keyboard, mouse, pad or calibrated wheel input");
            Check(Mathf.Abs(pad.leftStick.x.ReadUnprocessedValue()-heldSteer)<.0001f,"Queued raw virtual stick equals commanded value");
            Check(Mathf.Abs(pad.leftStick.x.ReadValue()-ExpectedProcessedStick(heldSteer))<.0001f,"Processed virtual stick matches normal InputSystem axis deadzone");
            Check(Mathf.Abs(s.Input.Steer-ExpectedDriverSteer(heldSteer))<.0001f&&(heldSteer!=0||Mathf.Abs(s.Input.Steer)<.0001f),"Ordinary DriverInput matches independently calculated processed-stick mapping; neutral has zero actual input");
            Check(Mathf.Abs(s.Input.Throttle-heldGas)<.01f&&Mathf.Abs(s.Input.Brake-heldBrake)<.01f&&
                Mathf.Abs(s.Input.Handbrake-(heldHand?1:0))<.01f,"Ordinary pedal/handbrake input observed");
        }
        IEnumerator Hold(double seconds)
        {
            double deadline=Time.realtimeSinceStartupAsDouble+seconds;
            while(Time.realtimeSinceStartupAsDouble<deadline){yield return null;yield return new WaitForEndOfFrame();Trace();}
            ObserveInput();
        }
        // QA-only binding to the producer's actual animation set, never a name-first fallback.
        // Keep list order for telemetry; sibling-index paths distinguish duplicate LOD names.
        internal static Transform[] ProductionSteeringMembers(CarVisual visual)
        {
            if(visual.Model!=3)
            {
                if(!visual.SteeringWheel)throw new InvalidOperationException("Missing ordinary steering member");
                return new[]{visual.SteeringWheel};
            }
            var candidates=visual.GetComponentsInChildren<SingleSeatCandidate>(true);
            if(candidates.Length!=1)throw new InvalidOperationException("Expected exactly one production single-seat candidate");
            var candidate=candidates[0];
            var field=typeof(SingleSeatCandidate).GetField("steering",BindingFlags.Instance|BindingFlags.NonPublic);
            var members=field?.GetValue(candidate) as List<Transform>;
            if(members==null||members.Count==0||members.Any(t=>!t)||members.Distinct().Count()!=members.Count)
                throw new InvalidOperationException("Missing/null/duplicate authoritative single-seat steering membership");
            var expected=candidate.GetComponentsInChildren<Transform>(true)
                .Where(t=>t.name=="Steering wheel"||t.name=="Steering-relative instruments").ToArray();
            if(!members.Any(t=>t.name=="Steering wheel")||members.Count(t=>t.name=="Steering-relative instruments")!=1||
               expected.Length!=members.Count||expected.Any(t=>!members.Contains(t)))
                throw new InvalidOperationException("Authoritative single-seat membership differs from all wheel LODs and instruments");
            return members.ToArray();
        }
        internal static string MemberPath(Transform root,Transform member)
        {
            var parts=new List<string>();
            for(var t=member;t!=root;t=t.parent)
            {
                if(!t)throw new InvalidOperationException("Steering member is outside visual hierarchy");
                parts.Add(t.name+"["+t.GetSiblingIndex()+"]");
            }
            parts.Reverse();return string.Join("/",parts);
        }
        bool AllAtRest()=>wheelMembers.All(m=>Quaternion.Angle(m.transform.localRotation,m.rest)<.02f);
        JArray MemberTelemetry()
        {
            var result=new JArray();
            foreach(var m in wheelMembers)result.Add(new JObject{["path"]=m.path,["name"]=m.transform.name,["restObserved"]=m.restObserved,
                ["localRotation"]=Q(m.transform.localRotation),["restRotation"]=Q(m.rest),["localPosition"]=V(m.transform.localPosition),
                ["restLocalPosition"]=V(m.position),["localScale"]=V(m.transform.localScale),
                ["axisVehicle"]=V(s.Car.transform.InverseTransformDirection(m.transform.TransformDirection(axis))),
                ["restAxisVehicle"]=V(m.rake),["targetDegrees"]=s.Input.Steer*450*(s.Car.Visual.Model==0?1:s.Car.Visual.Model==3?-.3f:-1)});
            return result;
        }
        JObject Geometry(bool requireHorizontal)
        {
            var result=new JObject();int count=0;
            foreach(var f in shaft.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("InteriorSteeringWheel",StringComparison.Ordinal)))
            {
                Vector3 span=Vector3.zero;bool found=false;var vertices=f.sharedMesh.vertices;
                foreach(var right in vertices.Where(v=>v.x>.005f))
                {
                    foreach(var left in vertices)
                    {
                        if(left.x>=-.005f||Mathf.Abs(left.x+right.x)>=.0001f||Mathf.Abs(left.y-right.y)>=.0001f||Mathf.Abs(left.z-right.z)>=.0001f)continue;
                        span=s.Car.transform.InverseTransformVector(f.transform.TransformVector(right-left)).normalized;found=true;break;
                    }
                    if(found)break;
                }
                Check(found,"Actual bilateral mesh landmark exists: "+f.name);
                result[f.name]=V(span);count++;
                if(requireHorizontal)Check(Vector3.Dot(span,Vector3.right)>.999999f,"Actual mesh rim/hub horizontal at neutral: "+f.name);
            }
            if(requireHorizontal)Check(count==4,"All four Brook authored steering meshes measured");return result;
        }
        static JArray V(Vector3 v)=>new JArray(v.x,v.y,v.z);
        static JArray Q(Quaternion q)=>new JArray(q.x,q.y,q.z,q.w);
        static string Hash(byte[] bytes){using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static string Fingerprint(GameObject asset)
        {
            using var stream=new MemoryStream();using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
                foreach(var t in asset.GetComponentsInChildren<Transform>(true))
                {
                    writer.Write(t.name);foreach(float n in new[]{t.localPosition.x,t.localPosition.y,t.localPosition.z,t.localRotation.x,t.localRotation.y,t.localRotation.z,t.localRotation.w})writer.Write(n);
                    var f=t.GetComponent<MeshFilter>();if(!f||!f.sharedMesh)continue;
                    foreach(var v in f.sharedMesh.vertices){writer.Write(v.x);writer.Write(v.y);writer.Write(v.z);}foreach(int i in f.sharedMesh.triangles)writer.Write(i);
                }
            return Hash(stream.ToArray());
        }
        IEnumerator Capture(string name,bool brook,bool neutralCheck)
        {
            yield return new WaitForEndOfFrame();ObserveInput();
            Check(Screen.fullScreen&&Screen.width>=1280&&Screen.height>=720,"Measured native fullscreen drawable at least 1280x720");
            Check(s.View.Mode==2&&!s.View.DevelopmentCockpitEye.HasValue&&!s.View.Preview&&
                Vector3.Distance(s.View.transform.position,s.Car.transform.TransformPoint(s.Car.Visual.CockpitEye))<.001f,"Production cockpit eye and camera mode 2");
            if(neutralCheck)Check(Mathf.Abs(s.Input.Steer)<.0001f&&Mathf.Abs(s.Car.Steering)<.01f&&AllAtRest(),"Captured neutral has zero actual input, front steering and settled cosmetic wheel");
            foreach(var m in wheelMembers)
                Check(m.restObserved&&Vector3.Distance(m.position,m.transform.localPosition)<.0001f&&
                    Vector3.Distance(m.scale,m.transform.localScale)<.0001f&&
                    Vector3.Dot(m.rake.normalized,s.Car.transform.InverseTransformDirection(m.transform.TransformDirection(axis)).normalized)>.999999f,
                    "Captured member preserves source position, scale and rake: "+m.path);
            var texture=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            byte[] png;try{texture.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);texture.Apply();png=texture.EncodeToPNG();}finally{Destroy(texture);}
            File.WriteAllBytes(Path.Combine(Output,name+".png"),png);
            var car=s.Car;var front=new JArray();foreach(int i in new[]{1,3})front.Add(V(car.Visual.Wheels[i].localRotation*Vector3.right));
            samples.Add(new JObject{["name"]=name,["realtime"]=Time.realtimeSinceStartupAsDouble,["width"]=Screen.width,["height"]=Screen.height,["fullscreenMode"]=Screen.fullScreenMode.ToString(),
                ["captureSha256"]=Hash(png),["inputDevice"]=s.Input.DeviceName,["virtualPadId"]=pad.deviceId,["actualInput"]=s.Input.Steer,["actualSteeringDegrees"]=car.Steering,["commandStick"]=heldSteer,["rawStick"]=pad.leftStick.x.ReadUnprocessedValue(),["processedStick"]=pad.leftStick.x.ReadValue(),
                ["expectedProcessedStick"]=ExpectedProcessedStick(heldSteer),["expectedDriverSteer"]=ExpectedDriverSteer(heldSteer),
                ["defaultDeadzoneMin"]=InputSystem.settings.defaultDeadzoneMin,["defaultDeadzoneMax"]=InputSystem.settings.defaultDeadzoneMax,
                ["throttle"]=s.Input.Throttle,["brake"]=s.Input.Brake,["handbrake"]=s.Input.Handbrake,["speed"]=car.AbsoluteSpeed,["damage"]=car.Damage,
                ["position"]=V(car.Body.position),["rotation"]=Q(car.Body.rotation),["wheelGrounded"]=new JArray(car.WheelGrounded),["supportNames"]=new JArray(car.ContactSurfaceNames),
                ["sourceSpinAxisLocal"]=V(axis),["shaftAxisVehicle"]=V(car.transform.InverseTransformDirection(shaft.TransformDirection(axis))),["shaftLocalRotation"]=Q(shaft.localRotation),["animatedMembers"]=MemberTelemetry(),
                ["shaftVehiclePosition"]=V(car.transform.InverseTransformPoint(shaft.position)),["neutralRotation"]=Q(neutral),["frontWheelAxles"]=front,
                ["geometry"]=brook?Geometry(neutralCheck):new JObject(),["sourceAssetGeometrySha256"]=sourceHash});
            File.WriteAllText(Path.Combine(Output,"steering-samples.json"),samples.ToString());
        }
        IEnumerator Settle(bool brook)
        {
            double deadline=Time.realtimeSinceStartupAsDouble+12;int settled=0;
            while(settled<3)
            {
                yield return null;yield return new WaitForEndOfFrame();
                Trace();bool zero=Mathf.Abs(s.Input.Steer)<.0001f&&Mathf.Abs(s.Car.Steering)<.01f&&AllAtRest();
                settled=zero?settled+1:0;if(Time.realtimeSinceStartupAsDouble>deadline)throw new TimeoutException("Actual input/roadwheel/cosmetic release failed to reach zero within 12 real seconds");
            }
            ObserveInput();if(brook)Geometry(true);
        }
        IEnumerator ModelChecks(string label,bool brook)
        {
            wheelMembers.Clear();var productionMembers=ProductionSteeringMembers(s.Car.Visual);
            foreach(var t in productionMembers)wheelMembers.Add(new ObservedMember{transform=t,path=MemberPath(s.Car.Visual.transform,t)});
            Check(wheelMembers.Count>0,"All authoritative cockpit steering members bound for "+label);
            // Legacy single-shaft fields remain a compatibility view; every assertion below measures all members.
            shaft=wheelMembers[0].transform;axis=brook?Vector3.up:Vector3.forward;
            Controls();yield return Hold(.4);neutral=shaft.localRotation;
            foreach(var m in wheelMembers){m.rest=m.transform.localRotation;m.position=m.transform.localPosition;m.scale=m.transform.localScale;
                m.rake=s.Car.transform.InverseTransformDirection(m.transform.TransformDirection(axis));m.restObserved=true;}
            Vector3 restAxis=s.Car.transform.InverseTransformDirection(shaft.TransformDirection(axis));
            if(brook)
            {
                var asset=Resources.Load<GameObject>("Vehicles/CarConcept");var source=asset.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="InteriorSteeringCylinder");
                sourceAxis=asset.transform.InverseTransformDirection(source.up).normalized;sourcePosition=asset.transform.InverseTransformPoint(source.position);
                var metric=VehicleDimensions.ForModel(0);sourcePosition=new Vector3(sourcePosition.x*1.03f*metric.LegacyBodyXScale,sourcePosition.y,sourcePosition.z*.9715f-.0833f);
                Check(Vector3.Dot(restAxis.normalized,sourceAxis)>.999999f,"Brook source shaft/rake preserved");
                Check(shaft.parent==s.Car.transform,"Brook shaft remains directly owned by vehicle");
                // Compare the direct-child coordinate written by the adapter.
                // A world-position round trip loses millimetres at Earth scale.
                Check(Vector3.Distance(shaft.localPosition,sourcePosition)<.001f,"Brook source shaft position preserved in its exact vehicle-local frame");
            }
            yield return Settle(brook);yield return Capture(label+"-neutral",brook,true);
            foreach(float stick in new[]{ProofStick,-ProofStick})
            {
                Controls(stick);yield return Hold(1.2);
                Check(s.Input.Steer*stick>0&&Mathf.Abs(s.Input.Steer)>.01f,"Small stick reached actual DriverInput with correct sign");
                Check(s.Car.Steering*stick>0&&Mathf.Abs(s.Car.Steering)>.1f,"Actual front steering follows small stick");
                foreach(int i in new[]{1,3})
                {
                    var axle=s.Car.Visual.Wheels[i].localRotation*Vector3.right;
                    Check(-axle.z*stick>0,"Actual front wheel pivot follows input: "+i);
                }
                float angle=s.Input.Steer*450*(brook?1:s.Car.Visual.Model==3?-.3f:-1);
                foreach(var m in wheelMembers)
                {
                    Check(Quaternion.Angle(m.transform.localRotation,m.rest*Quaternion.AngleAxis(angle,axis))<.1f,
                        "Elapsed visible member reached actual input target and model spin axis: "+m.path);
                    var delta=Quaternion.Inverse(m.rest)*m.transform.localRotation;
                    Vector3 upper=brook?Vector3.forward:Vector3.up;
                    Check((delta*upper).x*stick>0&&Quaternion.Angle(m.rest,m.transform.localRotation)>.2f,
                        "Visible member responds with production spin direction: "+m.path);
                }
                yield return Capture(label+(stick>0?"-positive":"-negative"),brook,false);
                Controls();yield return Settle(brook);yield return Capture(label+(stick>0?"-release-positive":"-release-negative"),brook,true);
                foreach(var m in wheelMembers)
                    Check(Vector3.Dot(m.rake.normalized,s.Car.transform.InverseTransformDirection(m.transform.TransformDirection(axis)).normalized)>.999999f&&
                        Vector3.Distance(m.position,m.transform.localPosition)<.0001f&&Vector3.Distance(m.scale,m.transform.localScale)<.0001f,
                        "Source rest/rake, position and scale preserved after elapsed release: "+m.path);
            }
            models.Add(new JObject{["model"]=label,["passed"]=true,["animatedMembers"]=MemberTelemetry(),["oracle"]=brook?"actual bilateral authored mesh horizontal":"return to observed source rest/rake only; unknown mesh neutral not asserted"});
        }
        IEnumerator Movement()
        {
            var car=s.Car;Check(car.WheelGrounded.All(x=>x)&&car.RoadSurface,"Starting road supports all four real wheels");
            Vector3 start=car.Body.position;Quaternion heading=car.Body.rotation;float damage=car.Damage;double beganMove=Time.realtimeSinceStartupAsDouble;
            Controls(0,.22f,0,false);yield return Hold(2);Check(!car.ParkingBrakeApplied,"Ordinary throttle released automatic parking brake");
            yield return Capture("brook-moving-zero",true,true);
            var moving=(JObject)samples[samples.Count-1];
            bool movingSupported=((JArray)moving["wheelGrounded"]).Count==4&&((JArray)moving["wheelGrounded"]).All(value=>value.Value<bool>());
            float movingSpeed=moving["speed"].Value<float>(),movingDamage=moving["damage"].Value<float>();
            float distance=Vector3.Distance(start,car.Body.position);float headingChange=Quaternion.Angle(heading,car.Body.rotation);
            var movement=new JObject{["kind"]="ordinary-pedal straight observation",["elapsed"]=Time.realtimeSinceStartupAsDouble-beganMove,["distanceMetres"]=distance,
                ["headingChangeDegrees"]=headingChange,["damageIncreaseAtMovingCapture"]=movingDamage-damage,["allWheelsSupportedAtMovingCapture"]=movingSupported,["movingCaptureSpeed"]=movingSpeed,["moved"]=distance>.3f&&movingSpeed>.1f};samples.Add(movement);
            Controls();double stop=Time.realtimeSinceStartupAsDouble+12;while(car.AbsoluteSpeed>.1f){if(Time.realtimeSinceStartupAsDouble>stop)throw new TimeoutException("Ordinary braking did not stop car");yield return null;}
            yield return Settle(true);yield return Capture("brook-braked-zero",true,true);
            Check(distance>.3f&&movingSpeed>.1f,"Actual physical movement exceeded 0.3m and moving capture retained nonzero speed");
            Check(headingChange<8&&movingDamage-damage<.1f&&car.Damage-damage<.1f&&movingSupported&&car.WheelGrounded.All(x=>x),"Moving zero-input capture and final stop stayed supported and below the ordinary smoke collision-damage guard");
        }
        IEnumerator Exercise()
        {
            Guard();var args=Environment.GetCommandLineArgs();mode=args[Array.IndexOf(args,Flag)+1];
            oldBackground=InputSystem.settings.backgroundBehavior;InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            foreach(var d in InputSystem.devices.ToArray())if(d.enabled&&(d is Keyboard||d is Mouse||d is Gamepad)){disabled.Add(d);InputSystem.DisableDevice(d);}
            double deadline=Time.realtimeSinceStartupAsDouble+600;
            while(!(s=FindFirstObjectByType<GameSession>())||!s.BootReady||!s.DrivePresentationReady)
            {
                if(s&&(s.BootFailed||s.DrivePresentationFailed))throw new IOException(s.BootStatus+" / "+s.DrivePresentationIssue);
                if(Time.realtimeSinceStartupAsDouble>deadline)throw new TimeoutException("Real BootReady/DrivePresentationReady not reached");yield return null;
            }
            Guard();Check(s.Profile.garage.Active.model==0,"Required Brook starting fixture active; no placement bypass");
            Check(s.Input.enabled,"Production DriverInput remains enabled");oldWheel=s.Profile.wheelEnabled;oldVolume=s.Profile.volume;oldGarage=s.Profile.garage.Clone();profileChanged=true;s.Profile.wheelEnabled=false;s.Profile.volume=0;
            pad=InputSystem.AddDevice<Gamepad>("EarthUnscriptedSteeringAlignmentProof");pad.MakeCurrent();
            Check(!s.View.DevelopmentCockpitEye.HasValue,"No development cockpit eye override");s.View.Mode=2;s.ResumeDrive();
            sourceHash=Fingerprint(Resources.Load<GameObject>("Vehicles/CarConcept"));
            yield return ModelChecks("brook",true);yield return Movement();
            if(mode=="matrix")
            {
                var camper=ImportedVehicleCatalogue.Find("earthunscripted.vw-splittie");
                var offroad=ImportedVehicleCatalogue.Find("earthunscripted.hekla-formula-offroad");
                Check(camper!=null&&offroad!=null,"Explicit matrix requires camper and offroad packs; unavailable is a failure, never silent skip");
                var entries=new[]{camper,offroad};
                var targets=new List<int>{1,2,3};targets.AddRange(entries.Select(e=>e.Model).Distinct());
                foreach(int model in targets)
                {
                    Check(s.Car.AbsoluteSpeed<.1f,"Vehicle stationary before normal selection callback");s.SetMenu(true);
                    var entry=model>=ImportedVehicleCatalogue.BuiltInCount?ImportedVehicleCatalogue.Get(model):null;var owned=new OwnedCar{id="steering-proof-"+Guid.NewGuid().ToString("N"),model=model,packVehicleId=entry?.Settings.Id,paint=1};
                    fixtures.Add(owned);s.Profile.garage.cars.Add(owned);int credits=s.Economy.Credits;
                    Check(s.SelectOwnedVehicle(owned.id),"Normal owned-car menu callback accepts model "+model+": "+s.Notice);
                    Check(s.Economy.Credits==credits,"Disposable owned fixture selection charges no credits");s.ResumeDrive();
                    yield return ModelChecks("model-"+model,false);
                }
            }
            Check(Fingerprint(Resources.Load<GameObject>("Vehicles/CarConcept"))==sourceHash,"Source prefab transforms and actual mesh bytes unchanged in memory");
            Check(errors.Count==0,"No native runtime errors or exceptions");
        }
    }
}
