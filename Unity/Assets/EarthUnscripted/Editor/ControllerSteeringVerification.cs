using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
namespace EarthUnscripted.Editor
{
    public static class ControllerSteeringVerification
    {
        static int checks;
        static void Need(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
        public static void Run()
        {
            string output=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");
            try
            {
                var table=new JArray();
                foreach(float speed in new[]{0f,5f,13.4112f,22.352f,31.2928f,35f,50f})
                {
                    float previous=0;
                    for(int i=0;i<=100;i++)
                    {
                        float stick=i/100f,value=Core.GamepadSteering.Target(stick,speed);
                        Need(value>=previous-.000001f&&value<=stick+.000001f,"monotonic bounded stick response");
                        Need(Mathf.Abs(Core.GamepadSteering.Target(-stick,speed)+value)<.000001f,"left/right symmetry");
                        Need(Mathf.Abs(Core.GamepadSteering.Target(stick,-speed)-value)<.000001f,"reverse speed symmetry");
                        if(speed<=5)Need(Mathf.Abs(value-stick)<.000001f,"low-speed manoeuvring unchanged");previous=value;
                    }
                    table.Add(new JObject{["speedMph"]=speed*2.2369363,["tenPercentStick"]=Core.GamepadSteering.Target(.1f,speed),["twentyPercentStick"]=Core.GamepadSteering.Target(.2f,speed),["fullStick"]=Core.GamepadSteering.Target(1,speed)});
                }
                Need(Core.GamepadSteering.Target(.2f,31.2928f)<.06f,"70mph small-stick command reduced at least70percent");
                float a=0,b=0;for(int i=0;i<100;i++)a=Core.GamepadSteering.Step(a,.5f,35,.01f);for(int i=0;i<50;i++)b=Core.GamepadSteering.Step(b,.5f,35,.02f);
                Need(Mathf.Abs(a-b)<.00001f,"frame-rate independent smoothing");
                var root=new GameObject("Actual controller input regression");var input=root.AddComponent<DriverInput>();input.Profile=new PlayerProfile();
                var car=root.AddComponent<VehicleController>();car.Input=input;var pad=InputSystem.AddDevice<Gamepad>();var keyboard=InputSystem.AddDevice<Keyboard>();input.VerificationInput=true;input.VerificationPad=pad;input.VerificationKeyboard=keyboard;
                var update=typeof(DriverInput).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic);var steer=typeof(VehicleController).GetMethod("HumanSteeringCommand",BindingFlags.Instance|BindingFlags.NonPublic);
                InputSystem.QueueStateEvent(pad,new GamepadState{leftStick=new Vector2(.4f,0),rightTrigger=1});InputSystem.Update();update.Invoke(input,null);
                Need(input.Throttle>.99f&&input.Brake<.01f&&input.GamepadSteeringActive,"ordinary right trigger reaches enabled reader with controller ownership");
                float low=(float)steer.Invoke(car,new object[]{input.Steer,0f,.01f});Need(Mathf.Abs(low-input.Steer)<.000001f,"parking stick command unchanged in actual controller");
                float high=0;for(int i=0;i<300;i++)high=(float)steer.Invoke(car,new object[]{input.Steer,31.2928f,.01f});Need(high<input.Steer*.4f,"actual human controller receives speed-dependent reduction");
                car.NetworkDriven=true;Need((float)steer.Invoke(car,new object[]{.4f,35f,.01f})==.4f,"network/AI actuator path unchanged");car.NetworkDriven=false;
                InputSystem.QueueStateEvent(pad,new GamepadState());InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.D));InputSystem.Update();update.Invoke(input,null);
                Need(!input.GamepadSteeringActive&&(float)steer.Invoke(car,new object[]{input.Steer,35f,.01f})==input.Steer,"keyboard path unchanged");
                InputSystem.RemoveDevice(pad);InputSystem.RemoveDevice(keyboard);UnityEngine.Object.DestroyImmediate(root);
                int coverageChecks=DrivingCoverageEndVerification.Run();
                Directory.CreateDirectory(output);File.WriteAllText(output+"-controls.json",new JObject{["passed"]=true,["checks"]=checks,["coverageChecks"]=coverageChecks,["response"]=table,["scope"]="Human controller shaping and real opposite-oneway bridge fixtures; absent-asphalt, dead-end and reverse guards retained"}.ToString());
                var settings=new ScriptCompilationSettings{target=BuildTarget.StandaloneOSX,group=BuildTargetGroup.Standalone,subtarget=(int)StandaloneBuildSubtarget.Player,options=ScriptCompilationOptions.None};PlayerBuildInterface.CompilePlayerScripts(settings,output);
                Need(File.Exists(Path.Combine(output,"Assembly-CSharp.dll")),"player assembly");EditorApplication.Exit(0);
            }
            catch(Exception error){Debug.LogException(error);File.WriteAllText(output+"-failure.json",new JObject{["passed"]=false,["checks"]=checks,["error"]=error.ToString()}.ToString());EditorApplication.Exit(1);}
        }
    }
}
