using System;using System.IO;using System.Reflection;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEngine;using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class GTAudioHapticContracts
 {
  static int checks;static void Need(bool ok,string why){checks++;if(!ok)throw new InvalidOperationException("GT audio/haptics: "+why);}
  static PhysicalAudioWheelFrame W(float use=.95f,float slip=0,float lat=0)=>new PhysicalAudioWheelFrame{Grounded=true,NormalLoadN=3000,CapacityN=3000,LongitudinalForceN=use*3000,LongitudinalMps=20,CircumferentialMps=20*(1+slip),SignedSlip=slip,LateralMps=lat};
  public static JObject RunContracts()
  {
   checks=0;Need(!Application.isPlaying,"Editor contract run only");ControllerFeedbackVerification.Run();TyreAudioVerification.Run();
   var edge=PhysicalVehicleAudioRules.Grip(W(),TyreSoundKind.Road,TyreSoundSurface.Asphalt,0);Need(edge.Edge>0&&edge.Slide==0&&edge.Spin==0,"actual force utilisation only produces edge layer");
   var wheel=W(1,1);wheel.LongitudinalMps=0;wheel.CircumferentialMps=25;Need(PhysicalVehicleAudioRules.Grip(wheel,TyreSoundKind.Road,TyreSoundSurface.Asphalt,0).Spin>0,"stationary ground wheelspin sound");wheel.Grounded=false;var air=PhysicalVehicleAudioRules.Grip(wheel,TyreSoundKind.Road,TyreSoundSurface.Asphalt,0);Need(air.Edge+air.Slide+air.Spin==0,"airborne slip silent");
   var q=new GripHapticInput{Known=true,LoadedWheels=4,Use=.95f,SpeedMps=20};var h=new DrivingHaptics();h.SetPhysicalGrip(q);HapticMotors m=default;for(int i=0;i<30;i++)m=h.Tick(.01f,true,true,20,0,0,0,HapticSurface.Asphalt,1);Need(m.Low>0&&m.High>0,"physical near-grip warning at zero steering input");
   q.Slip=.5f;q.SideVelocitySum=12000;q.NormalLoadSum=4000;h.SetPhysicalGrip(q);int cut=0;for(int i=0;i<50;i++){m=h.Tick(.01f,true,true,20,0,0,0,HapticSurface.Asphalt,1);if(h.LastPhysicalGrip.BreakawayCut){cut++;Need(h.LastPhysicalGrip.LeftLow==0&&h.LastPhysicalGrip.RightHigh==0,"breakaway suppresses grip only");}}Need(cut>=12&&cut<=13&&m.High>m.Low*2,"brief cut followed by right-biased return");
   var crash=new DrivingHaptics();crash.SetPhysicalGrip(q);crash.Impact(9);var impact=crash.Tick(.01f,true,true,20,0,2,0,HapticSurface.Asphalt,1);Need(crash.LastPhysicalGrip.BreakawayCut&&impact.Low>.7f&&impact.High>.6f,"breakaway never masks bumps or collision impacts");
   crash.Menu(MenuPulse.Confirm);Need(crash.Tick(.01f,false,true,20,0,0,0,HapticSurface.Asphalt,1).High>0,"menu feedback retained while paused");Need(crash.Tick(.01f,false,true,20,0,0,0,HapticSurface.Asphalt,0).High==0,"master strength zero silences all layers");crash.Reset();Need(crash.Tick(.01f,false,false,0,0,0,0,HapticSurface.Asphalt,1).High==0,"reset stops every layer");
   var voices=new JArray();foreach(PhysicalEngineVoice voice in Enum.GetValues(typeof(PhysicalEngineVoice)))foreach(float rpm in new[]{850f,3200f,6500f})
   {
    var synth=new PhysicalEngineVoiceSynth();double energy=0;float peak=0;for(int i=0;i<24000;i++){float x=synth.Sample(rpm,.7f,voice,48000);Need(!float.IsNaN(x)&&!float.IsInfinity(x)&&Mathf.Abs(x)<=1,"finite bounded engine PCM");energy+=x*x;peak=Math.Max(peak,Math.Abs(x));}int cylinders=voice==PhysicalEngineVoice.InlineSix?6:voice==PhysicalEngineVoice.CrossPlaneV8?8:4;Need(Math.Abs(synth.FiringEvents-rpm*cylinders/240)<=1.1,"actual supplied RPM controls firing frequency");Need(energy/24000>1e-5,"nonzero engine PCM");Need(synth.Sample(0,1,voice,48000)==0,"stopped engine no combustion pulse");voices.Add(new JObject{["voice"]=voice.ToString(),["rpm"]=rpm,["rms"]=Math.Sqrt(energy/24000),["peak"]=peak,["events"]=synth.FiringEvents});
   }
   var type=Type.GetType("EarthUnscriptedAudioDeviceTests.DeviceCommandProbe, EarthUnscripted.AudioDeviceContracts",true);var command=JObject.Parse((string)type.GetMethod("Run",BindingFlags.Public|BindingFlags.Static).Invoke(null,null));Need((string)command["status"]=="passed","actual virtual USB DualSense serialization");
   return new JObject{["status"]="passed",["checks"]=checks,["voices"]=voices,["virtualDualSenseUSB"]=command,["runtimeAssemblySha256"]=Hash(typeof(VehicleController).Assembly.Location),["editorAssemblySha256"]=Hash(typeof(GTAudioHapticContracts).Assembly.Location),["scope"]="Pure envelopes/PCM plus existing controller feedback/tyre contracts and virtual USB command path. Not native subjective audio or connected DualSense hardware/HD-haptics acceptance."};
  }
  static string Hash(string p){using var s=System.Security.Cryptography.SHA256.Create();return BitConverter.ToString(s.ComputeHash(File.ReadAllBytes(p))).Replace("-","").ToLowerInvariant();}
  public static void Run()
  {
   int code=1;JObject result;try{result=RunContracts();code=0;}catch(Exception e){Debug.LogException(e);result=new JObject{["status"]="failed",["checks"]=checks,["error"]=e.ToString()};}var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedGTReport");string p=at>=0?args[at+1]:Path.Combine(Path.GetTempPath(),"earth33-GT-audio-haptic-result.json");File.WriteAllText(p,result.ToString());Debug.Log("GT AUDIO HAPTICS "+result["status"]+" "+checks);EditorApplication.Exit(code);
  }
 }
}
