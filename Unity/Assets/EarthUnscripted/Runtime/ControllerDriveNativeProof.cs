using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
namespace EarthUnscripted
{
    /// <summary>Opt-in disposable-profile replay of the reported Prince of Wales
    /// bridge hold. Uses the ordinary enabled human reader and an InputSystem pad,
    /// with production parking/road support/physical powertrain gates intact.</summary>
    public sealed class ControllerDriveNativeProof : MonoBehaviour
    {
        public const string Flag="-earthUnscriptedControllerDriveProof";
        public static bool Requested=>Array.IndexOf(Environment.GetCommandLineArgs(),Flag)>=0;
        GameSession session;Gamepad pad;string output;bool done;readonly JArray rows=new JArray();
        double started;Vector3 initial;float maximumThrottle,maximumSpeed;bool oldFilterRefuses;
        void Awake(){var args=Environment.GetCommandLineArgs();output=Path.GetFullPath(args[Array.IndexOf(args,Flag)+1]);Directory.CreateDirectory(output);Application.runInBackground=true;}
        static void Need(bool ok,string why){if(!ok)throw new Exception(why);}
        IEnumerator Start()
        {
            var work=Run();while(!done){bool more=false;object current=null;Exception error=null;try{more=work.MoveNext();if(more)current=work.Current;}catch(Exception e){error=e;}if(error!=null){Finish(error.ToString());yield break;}if(!more)yield break;yield return current;}
        }
        IEnumerator Run()
        {
            double until=Time.realtimeSinceStartupAsDouble+180;
            while(!(session=FindFirstObjectByType<GameSession>())||!session.BootReady){Need(Time.realtimeSinceStartupAsDouble<until,"Boot timeout");yield return null;}
            Need(!DeveloperCandidateAdmission.Requested&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.VerificationOutput!=null,"Disposable beta profile required");
            var host=session.World.AutomaticWorld;Need(host!=null,"Reported real map required");
            var road=host.Region.roads.FirstOrDefault(r=>r.NativeSourceWay=="2954403");Need(road!=null,"Reported bridge source2954403 present");
            var projection=host.Region.ProjectRoadForVehicle(session.Car.Body.position,session.Car.RoadSupportHeight);
            Need(projection.Road!=null&&projection.Road.NativeSourceWay==road.NativeSourceWay,"Saved reported bridge pose retained");
            host.Region.RoadPoint(projection.Road,projection.Source.SourceDistance,out var forward);
            string node=projection.Road.start;
            var candidates=host.Region.RoadsAtJunction(node).Where(r=>r!=projection.Road&&r.id!=projection.Road.id).ToArray();
            oldFilterRefuses=candidates.Length>0&&candidates.All(r=>{int d=r.start==node?1:-1;return d>0?r.oneWay==-1:r.oneWay==1;});
            Need(oldFilterRefuses,"Original legal-direction filter really refuses this reported continuation");
            session.SetMenu(false);session.Input.enabled=true;
            Need(!session.Car.Body.isKinematic&&!session.Car.NetworkDriven,"Ordinary dynamic human car");
            var rest=session.Car.Body.position;rest.y=projection.Source.Point.y;
            Need(session.Car.TryInitializeSupportedRest(rest,Quaternion.LookRotation(-forward),out var reason,out _),"Supported reported pose: "+reason);
            initial=session.Car.Body.position;host.Renderer.ReadinessEvidenceEnabled=true;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            pad=InputSystem.AddDevice<Gamepad>("Isolated controller drive proof");pad.MakeCurrent();
            InputSystem.QueueStateEvent(pad,new GamepadState());
            yield return new WaitForSecondsRealtime(1);
            Need(session.Car.StreamingSpeedLimit>5,"Road safety horizon releases on physically connected asphalt: "+host.CoverageReason+" "+host.SupportedAheadMetres);
            started=Time.realtimeSinceStartupAsDouble;float next=0;
            InputSystem.QueueStateEvent(pad,new GamepadState{rightTrigger=.85f});
            while(Time.realtimeSinceStartupAsDouble-started<8)
            {
                maximumThrottle=Mathf.Max(maximumThrottle,session.Input.Throttle);maximumSpeed=Mathf.Max(maximumSpeed,session.Car.AbsoluteSpeed);
                float elapsed=(float)(Time.realtimeSinceStartupAsDouble-started);
                if(elapsed>=next){next=elapsed+.25f;rows.Add(new JObject{["seconds"]=elapsed,["x"]=session.Car.Body.position.x,["z"]=session.Car.Body.position.z,["throttle"]=session.Input.Throttle,["brake"]=session.Input.Brake,["parking"]=session.Car.ParkingBrakeApplied,["speedMps"]=session.Car.AbsoluteSpeed,["rpm"]=session.Car.PhysicalEngineRpm,["gear"]=session.Car.PhysicalGear,["coverage"]=host.CoverageReason,["ahead"]=host.SupportedAheadMetres,["speedLimitMps"]=float.IsPositiveInfinity(session.Car.StreamingSpeedLimit)?-1:session.Car.StreamingSpeedLimit,["contacts"]=session.Car.WheelGrounded.Count(x=>x),["damage"]=session.Car.Damage});}
                yield return null;
            }
            InputSystem.QueueStateEvent(pad,new GamepadState{leftTrigger=1});
            Need(maximumThrottle>.8f,"Controller right trigger reaches human reader");
            Need(Vector3.Distance(initial,session.Car.Body.position)>35&&maximumSpeed>5,"Physical forward drive crosses formerly blocked source junction");
            Need(session.Car.Damage<.1f,"No collision damage in replay");
            Finish(null);
        }
        void Finish(string error)
        {
            if(done)return;done=true;
            if(pad!=null){InputSystem.QueueStateEvent(pad,new GamepadState());InputSystem.RemoveDevice(pad);}
            File.WriteAllText(Path.Combine(output,"result.json"),new JObject{["passed"]=error==null,["error"]=error,["oldLegalFilterRefused"]=oldFilterRefuses,["maximumThrottle"]=maximumThrottle,["maximumSpeedMps"]=maximumSpeed,["distanceMetres"]=session?Vector3.Distance(initial,session.Car.Body.position):0,["rows"]=rows,["scope"]="Reported bridge opposite-oneway continuation; native ordinary controller reader, actual road support/parking/powertrain retained. Steering curve and ownership checked separately in Editor."}.ToString());
            Application.Quit(error==null?0:1);
        }
    }
}
