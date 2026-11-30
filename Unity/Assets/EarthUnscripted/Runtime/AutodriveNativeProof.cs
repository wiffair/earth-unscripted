using System;
using System.IO;
using System.Collections;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
namespace EarthUnscripted
{
    // Explicit private functional proof. Never installed automatically or run during human play.
    public static class AutodriveNativeProof
    {
        const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static double Now=>Time.realtimeSinceStartupAsDouble;
        static void Need(bool okay,string why){if(!okay)throw new InvalidOperationException("Auto-drive native proof: "+why);}
        static JObject Parse(string text){using(var reader=new JsonTextReader(new StringReader(text))){reader.DateParseHandling=DateParseHandling.None;return JObject.Load(reader);}}
        static JObject Ownership(GameSession owner)
        {
            var value=Parse(JsonUtility.ToJson(owner.Profile.garage));
            foreach(JObject car in (JArray)value["cars"]){car.Remove("physicalState");var race=car["raceTyres"] as JObject;if(race!=null){race.Remove("wear");race.Remove("temperatureC");}}
            return value;
        }
        static IEnumerator PressKey(Keyboard keyboard,Key key)
        {InputSystem.QueueStateEvent(keyboard,new KeyboardState(key));yield return null;yield return null;InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return null;yield return null;}
        static IEnumerator Image(string folder,string name)
        {yield return new WaitForEndOfFrame();ScreenCapture.CaptureScreenshot(Path.Combine(folder,name));yield return new WaitForSecondsRealtime(.3f);}
        static IEnumerator WaitDriving(GameSession owner,AutodriveController ai)
        {
            double at=Now;while(!ai.Driving){Need(Now-at<599,"AI request did not become ordinary driving within599s");Need(ai.Pending,"Actual AI request failed: "+ai.Status);Need(!owner.BootFailed,"Main owner failed");yield return null;}
            Need(owner.Input.enabled&&owner.Input.AutodriveControlOwned&&!owner.Menu,"AI ownership must preserve human auxiliary input and ordinary resume");
        }
        static Vector3 Destination(GameSession owner)
        {
            var host=owner.World.AutomaticWorld;var region=host.Region;var guide=owner.World.Route;
            float at=guide.Closest(owner.Car.Body.position,out _,out _);
            foreach(float ahead in new[]{240f,200f,160f,300f,120f})
            {
                float station=Mathf.Min(guide.Length-2,at+ahead);
                var projected=region.ProjectRoutePlanXZ(guide.At(station),guide.PlanarForward(station));
                if(projected.Road==null)continue;
                var point=region.DrivingLanePoint(projected.Road,projected.Point,guide.PlanarForward(station),out _);
                if(Vector3.Distance(point,owner.Car.Body.position)>=100&&host.Renderer.HasGeometryAt(point))return point;
            }
            throw new InvalidOperationException("No actual admitted road destination100m ahead in prepared geometry; proof must not invent a route");
        }
        public static IEnumerator Run(string output,Action<string> onPhase=null)
        {
            Need(DeveloperCandidateAdmission.ProofRequested&&DeveloperCandidateAdmission.Requested&&SinglePlayerBeta.OwnsSession&&PrivateBetaProductRoot.Active&&!DeveloperCandidateAdmission.HardwareOutputAllowed,"Explicit isolated proof with physical motors suppressed required");
            string verification=Path.GetFullPath(SinglePlayerBeta.VerificationOutput).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            Need(Path.GetFullPath(output).StartsWith(verification,StringComparison.Ordinal)&&Directory.Exists(output),"Existing own proof output folder required");
            var owner=UnityEngine.Object.FindFirstObjectByType<GameSession>();var ai=UnityEngine.Object.FindFirstObjectByType<AutodriveController>();
            Need(owner&&owner.BootReady&&!owner.BootFailed&&!owner.World.IsCircuit&&owner.World.AutomaticWorld&&!DeveloperTrackSession.Active&&!DeveloperRoadSession.Active&&ai,"Normal main-game actual owned car required");
            Need(owner.Input.enabled&&!owner.Profile.wheelEnabled,"Isolated fresh gamepad proof profile required");
            string originalPath=PlayerProfile.StoragePath,ownedId=owner.DrivenCar.id;int credits=owner.Profile.credits,mode=owner.Profile.transmissionMode;JObject owned=Ownership(owner);
            Need(ai.MotorwayMaxMph==100&&ai.OtherMaxMph==70,"New auto-drive defaults must be100/70");
            var ui=owner.GetComponent<DrivingUI>();var navigation=ui.Navigation;Need(navigation.Current==null,"Fresh normal navigation fixture required; do not replace an existing route");
            var beforeKeyboard=Keyboard.current;var beforePad=Gamepad.current;Keyboard keyboard=null;Gamepad pad=null;
            var report=new JObject();bool passed=false;string failure=null;double began=Now;
            try
            {
                keyboard=InputSystem.AddDevice<Keyboard>("PrivateAutodriveProofKeyboard");pad=InputSystem.AddDevice<Gamepad>("PrivateAutodriveProofPad");Need(!keyboard.native&&!pad.native,"Only newly created virtual devices may be controlled");keyboard.MakeCurrent();pad.MakeCurrent();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.QueueStateEvent(pad,new GamepadState());yield return null;yield return null;
                onPhase?.Invoke("autodrive-panel-and-map");owner.SetMenu(true);yield return PressKey(keyboard,Key.F9);Need((bool)typeof(AutodriveController).GetField("panel",Instance).GetValue(ai),"Actual F9 event must open the auto-drive panel");yield return Image(output,"autodrive-panel.png");yield return PressKey(keyboard,Key.F9);
                ui.ShowNavigationMap();yield return null;Need(navigation.IsOpen,"Public production navigation map must open");yield return Image(output,"autodrive-navigation-map.png");
                // Actual UI uses this same close/request/planner path. No route object or result is fabricated.
                typeof(DrivingNavigation).GetMethod("CloseMap",Instance).Invoke(navigation,new object[]{owner});owner.SetMenu(true);
                Vector3 target=Destination(owner);onPhase?.Invoke("autodrive-production-navigation-planning");
                typeof(DrivingNavigation).GetMethod("Request",Instance).Invoke(navigation,new object[]{owner,target,true});double plannedAt=Now;
                while(navigation.Current==null){Need(Now-plannedAt<599,"Genuine async navigation planner exceeded599s");Need(!owner.BootFailed,"Owner failed during route planning");yield return null;}
                Need(AutodriveInputRules.RouteUsable(navigation.Current.points)&&navigation.Current.Length>=75,"Actual planner must produce a usable sufficiently long route");
                report["navigation"]=new JObject{["actualRequestedDestination"]=new JArray(target.x,target.y,target.z),["plannedLengthMetres"]=navigation.Current.Length,["plannedPointCount"]=navigation.Current.points.Length,["heightKnown"]=owner.AutodriveNavigationHeightKnown(navigation.Current),["qualification"]="Existing private Request invoked reflectively, genuine async graph/atlas planner and ordinary completion bind Current. Public map open/render checked; clicking a destination/start button is not exercised. No fabricated route or physical pose."};
                onPhase?.Invoke("autodrive-instructor-enable");ai.Instructor=true;Need(ai.RequestEnable(),"Actual instructor enable: "+ai.Status);yield return WaitDriving(owner,ai);
                Need((string)ai.DriverReceipt["role"]=="InstructorReference"&&Math.Abs((double)ai.DriverReceipt["ability"]-.95)<1e-9,"Selected actual95 fixed instructor required");
                Vector3 start=owner.Car.Body.position;double motionAt=Now;bool throttle=false;
                while(Vector3.Distance(start,owner.Car.Body.position)<3){Need(Now-motionAt<45,"AI did not move actual car3m within45s");Need(ai.Driving,"AI stopped: "+ai.Status);throttle|=owner.Input.Throttle>.05f;yield return null;}
                Need(throttle,"Actual ordinary AI throttle must be consumed");
                onPhase?.Invoke("autodrive-camera-while-ai");int camera=owner.View.Mode;yield return PressKey(keyboard,Key.C);Need(owner.View.Mode==(camera+1)%7&&ai.Driving,"Actual camera cycling must remain available without cancelling AI");
                report["cameraDuringAi"]=new JObject{["before"]=camera,["after"]=owner.View.Mode,["drivingStillActive"]=ai.Driving};yield return Image(output,"autodrive-instructor-camera.png");
                onPhase?.Invoke("autodrive-steering-takeover");InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.D));yield return null;yield return null;Need(!ai.Driving&&!ai.Pending&&!owner.Input.AutodriveControlOwned,"Raw human steering must immediately return ownership");InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return null;yield return new WaitForSecondsRealtime(.35f);Need(!ai.Driving&&!ai.Pending,"AI must not restart when steering is released");
                onPhase?.Invoke("autodrive-stig-explicit-resume");ai.Instructor=false;ai.MotorwayMaxMph=88;ai.OtherMaxMph=55;Need(ai.RequestEnable(),"Explicit Stig resume: "+ai.Status);yield return WaitDriving(owner,ai);
                var stigReceipt=ai.DriverReceipt;Need((string)stigReceipt["role"]=="Learner"&&Math.Abs((double)stigReceipt["ability"]-.9)<1e-9,"Selected actual90 retained-feel Stig required");Need((float?)stigReceipt["parameters"]?["motorwayMaxMph"]==88&&(float?)stigReceipt["parameters"]?["otherMaxMph"]==55,"Custom driver targets must reach actual controller receipt");
                Vector3 resumed=owner.Car.Body.position;double resumeAt=Now;while(Vector3.Distance(resumed,owner.Car.Body.position)<2){Need(Now-resumeAt<30,"Re-enabled ordinary AI failed actual movement");Need(ai.Driving,"Resumed AI stopped: "+ai.Status);yield return null;}
                report["stigResumeReceipt"]=stigReceipt;report["resumedMotionMetres"]=Vector3.Distance(resumed,owner.Car.Body.position);
                onPhase?.Invoke("autodrive-f8-toggle");yield return PressKey(keyboard,Key.F8);Need(!ai.Driving&&!ai.Pending&&!owner.Input.AutodriveControlOwned,"Actual F8 toggle must return manual control");yield return PressKey(keyboard,Key.F8);yield return WaitDriving(owner,ai);
                onPhase?.Invoke("autodrive-brake-takeover");InputSystem.QueueStateEvent(pad,new GamepadState{leftTrigger=.6f});yield return null;yield return null;Need(!ai.Driving&&!ai.Pending&&!owner.Input.AutodriveControlOwned,"Raw brake must immediately take over");Need(owner.Input.Brake>.1f,"Ordinary manual input must consume human brake");InputSystem.QueueStateEvent(pad,new GamepadState());yield return null;yield return new WaitForSecondsRealtime(.25f);Need(!ai.Driving&&!ai.Pending,"AI must remain manual after releasing brake");
                onPhase?.Invoke("autodrive-pause-and-no-restart");Need(ai.RequestEnable(),"Explicit post-brake enable: "+ai.Status);yield return WaitDriving(owner,ai);yield return PressKey(keyboard,Key.Escape);Need(owner.Menu&&!ai.Driving&&!ai.Pending&&!owner.Input.AutodriveControlOwned,"Pause must relinquish AI control");owner.ResumeDrive();yield return new WaitForSecondsRealtime(.5f);Need(!ai.Driving&&!ai.Pending,"Ordinary game resume must not automatically re-enable AI");
                InputSystem.QueueStateEvent(pad,new GamepadState{leftTrigger=1});double stopAt=Now;while(owner.Car.AbsoluteSpeed>.5f){Need(Now-stopAt<30,"Ordinary human brake failed to stop within30s");yield return null;}InputSystem.QueueStateEvent(pad,new GamepadState());yield return null;owner.SetMenu(true);
                Need(PlayerProfile.StoragePath==originalPath&&owner.DrivenCar.id==ownedId&&owner.Profile.credits==credits&&owner.Profile.transmissionMode==mode&&JToken.DeepEquals(owned,Ownership(owner)),"Owned identity/upgrades/credits/profile path and saved human mode must survive actual auto-driving");
                Need(owner.Car.Damage<.001f,"Functional auto-drive must not damage the actual owned car");Need(owner.Input.enabled&&!owner.Input.AutodriveControlOwned,"Final ordinary manual input ownership restored");navigation.CancelRoute();ai.MotorwayMaxMph=100;ai.OtherMaxMph=70;yield return Image(output,"autodrive-manual-restored.png");
                report["ownershipPreserved"]=true;report["humanTransmissionModePreserved"]=mode;report["actualAiMotionMetres"]=Vector3.Distance(start,owner.Car.Body.position);report["status"]="passed";passed=true;
            }
            finally
            {
                try{ai.ReturnManual("MANUAL · private proof cleanup",false);owner?.SetMenu(true);}catch(Exception error){failure=error.ToString();}
                if(keyboard!=null){InputSystem.QueueStateEvent(keyboard,new KeyboardState());InputSystem.RemoveDevice(keyboard);}if(pad!=null){InputSystem.QueueStateEvent(pad,new GamepadState());InputSystem.RemoveDevice(pad);}
                if(beforeKeyboard!=null&&beforeKeyboard.added)beforeKeyboard.MakeCurrent();if(beforePad!=null&&beforePad.added)beforePad.MakeCurrent();
                if(!passed)report["status"]="failed-or-aborted";if(failure!=null)report["cleanupError"]=failure;report["wallSeconds"]=Now-began;report["scope"]="Short genuine navigation/ordinary AI movement, camera, raw steering/brake takeover, explicit resume, F8, pause and ownership checks. No complete route, physical device/listening feel, performance/fleet capacity or promoted road learning claim.";
                File.WriteAllText(Path.Combine(output,"autodrive-functional-result.json"),report.ToString());
            }
        }
    }
}
