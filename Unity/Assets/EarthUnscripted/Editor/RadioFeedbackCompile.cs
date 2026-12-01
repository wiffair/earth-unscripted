using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;
using EarthUnscripted.Radio;
namespace EarthUnscripted.Editor
{
    public static class RadioFeedbackCompile
    {
        public static void Run()
        {
            string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");int checks=0;
            void Need(bool ok,string name){if(!ok)throw new InvalidOperationException(name);checks++;}
            try
            {
                var lampRoot = new GameObject("Isolated beam contract");
                try
                {
                    var lamp = lampRoot.AddComponent<Light>();
                    lamp.transform.localPosition = new Vector3(.6f, .7f, 2.2f);
                    var position = lamp.transform.localPosition;
                    HeadlightTuning.Configure(lamp);
                    Need(lamp.intensity == 14400 && lamp.range == 160 && lamp.spotAngle == 46, "dipped beam reach");
                    Need(Quaternion.Angle(lamp.transform.localRotation, Quaternion.Euler(2,0,0)) < .001f, "dipped aim");
                    HeadlightTuning.ApplyBeam(lamp,true);
                    Need(lamp.intensity > 20000 && lamp.range == 200 && Quaternion.Angle(lamp.transform.localRotation, Quaternion.Euler(.5f,0,0)) < .001f, "high beam raises aim and reach");
                    Need(lamp.transform.localPosition == position, "authored emitter position preserved");
                    HeadlightTuning.ApplyBeam(lamp,false);
                    Need(lamp.intensity == 14400 && lamp.range == 160, "dipped restore after high beam");
                }
                finally { UnityEngine.Object.DestroyImmediate(lampRoot); }
                var display=new RadioTrackDisplay();
                var song=new RadioSegment{type="song",record=new JObject{{"artist","The Artist"},{"title","The Song"}}};
                display.Begin(song);Need(display.SongLabel=="The Artist — The Song","actual song artist/title");
                Need(display.Summary("Station")=="Station · The Artist — The Song","full radio screen song summary");
                song.record["title"]="Updated catalogue title";Need(display.SongLabel=="The Artist — The Song","active title snapshots actual segment");
                foreach(string type in new[]{"intro","jingle","drop","unknown"})
                {
                    display.Begin(new RadioSegment{type=type,record=new JObject{{"title","Internal clip name"},{"artist","Presenter"}}});
                    Need(display.SongLabel==""&&display.Summary("Station")=="Station",type+" never exposes speech/clip names");
                }
                display.Begin(song);display.Clear();Need(display.SongLabel=="","end/stop clears previous music");
                display.Begin(null);Need(display.SongLabel=="","no active clip has no title");
                display.Begin(new RadioSegment{type="song",record=new JObject{{"title","Title only"}}});Need(display.SongLabel=="Title only","missing artist has no stray separator");
                display.Begin(new RadioSegment{type="song"});Need(display.SongLabel=="","missing media metadata clears label");
                var muted=new DrivingHaptics();muted.Impact(6);muted.Menu(MenuPulse.Confirm);
                var zero=muted.Tick(.016f,true,true,15,1,2,0,HapticSurface.Asphalt,0);
                Need(zero.Low==0&&zero.High==0,"saved zero master explains lost vibration");
                var restored=new DrivingHaptics();restored.Impact(6);restored.Menu(MenuPulse.Confirm);
                var motors=restored.Tick(.016f,true,true,15,1,2,0,HapticSurface.Asphalt,.65f);
                Need(motors.Low>0&&motors.High>0&&motors.Low<=.65f&&motors.High<=.65f,"restored strength produces bounded road/impact feedback");
                Need(DeveloperCandidateAdmission.CanSendMotors(true,false,true,true,true),"manual candidate admits hardware output");
                Need(!DeveloperCandidateAdmission.CanSendMotors(true,true,true,true,true),"isolated proof remains hardware silent");
                var probe=Type.GetType("EarthUnscriptedAudioDeviceTests.DeviceCommandProbe, EarthUnscripted.AudioDeviceContracts",true);
                var usb=JObject.Parse((string)probe.GetMethod("Run",BindingFlags.Public|BindingFlags.Static).Invoke(null,null));
                Need((string)usb["status"]=="passed","virtual DualSense USB motor command path");
                File.WriteAllText(output+"-radio-feedback-checks.json",new JObject{["passed"]=true,["checks"]=checks,["dualSenseUSB"]=usb,["scope"]="Song-only actual-segment display; zero/restored feedback envelopes; virtual DualSense USB commands. Physical sensation requires user confirmation."}.ToString());
                if(!DriveTimeOnlyMode.Enabled)throw new Exception("Time-only compile flag required");
                Directory.CreateDirectory(output);
                var settings=new ScriptCompilationSettings{target=BuildTarget.StandaloneOSX,group=BuildTargetGroup.Standalone,subtarget=(int)StandaloneBuildSubtarget.Player,options=ScriptCompilationOptions.None};
                var result=PlayerBuildInterface.CompilePlayerScripts(settings,output);
                Need(File.Exists(Path.Combine(output,"Assembly-CSharp.dll")),"managed player compiled");
                File.WriteAllText(output+".json",new JObject{["passed"]=true,["assemblies"]=JArray.FromObject(result.assemblies),["scope"]="Radio display-only change; world worker/geometry unchanged"}.ToString());EditorApplication.Exit(0);
            }
            catch(Exception e){Debug.LogException(e);File.WriteAllText(output+"-failure.json",new JObject{["passed"]=false,["checks"]=checks,["error"]=e.ToString()}.ToString());EditorApplication.Exit(1);}
        }
    }
}
