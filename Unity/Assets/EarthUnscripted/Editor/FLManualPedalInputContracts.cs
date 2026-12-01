using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
namespace EarthUnscripted.Editor
{
    public static class FLManualPedalInputContracts
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PedalState:IInputStateTypeInfo
        {
            public FourCC format=>new FourCC('F','L','P','D');
            public float steer,gas,brake,clutch;public uint buttons;
        }
        static int checks;
        static void Need(bool ok,string message){checks++;if(!ok)throw new InvalidOperationException("FL manual input: "+message);}
        static void Near(float actual,float expected,string name){Need(Mathf.Abs(actual-expected)<.00001f,name+" actual="+actual+" expected="+expected);}
        static object DiagnosticField(object instance,string name)
        {
            for(Type t=instance?.GetType();t!=null;t=t.BaseType){var field=t.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);if(field!=null)return field.GetValue(instance);}return null;
        }
        static JObject DiagnosticUpdateState()
        {
            var result=new JObject{["updateMode"]=InputSystem.settings.updateMode.ToString(),["currentUpdateType"]=InputState.currentUpdateType.ToString()};
            var t=typeof(InputSystem).Assembly.GetType("UnityEngine.InputSystem.LowLevel.InputUpdate",false);
            if(t!=null)foreach(string name in new[]{"s_LatestUpdateType","s_LatestNonEditorUpdateType","s_UpdateStepCount"})result[name]=t.GetField(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(null)?.ToString();return result;
        }
        static JObject DiagnosticButton(InputDevice device,string name)
        {
            var button=device[name] as UnityEngine.InputSystem.Controls.ButtonControl;
            if(button==null)return new JObject{["controlName"]=name,["missingButton"]=true};
            bool checking=(bool?)button.GetType().GetProperty("needsToCheckFramePress",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(button)==true;
            var block=button.stateBlock;
            var result=new JObject{["path"]=button.path,["resolvedSameControl"]=ReferenceEquals(InputSystem.FindControl(button.path),button),["raw"]=button.ReadUnprocessedValue(),["processed"]=button.ReadValue(),["isPressed"]=button.isPressed,["alreadyCheckingFramePress"]=checking,["deviceWasUpdatedThisFrame"]=device.wasUpdatedThisFrame,["relativeByteOffset"]=block.byteOffset-device.stateBlock.byteOffset,["bitOffset"]=block.bitOffset,["sizeInBits"]=block.sizeInBits,["format"]=block.format.ToString()};
            // This getter registers mutable edge tracking on first access. Do not
            // prime it diagnostically before the ordinary runtime has done so.
            result["wasPressedThisFrame"]=checking?new JValue(button.wasPressedThisFrame):JValue.CreateNull();
            foreach(string field in new[]{"m_CurrentUpdateStepCount"})result[field]=DiagnosticField(device,field)?.ToString();
            foreach(string field in new[]{"m_UpdateCountLastPressed","m_UpdateCountLastPressedEditor","m_LastUpdateWasPress","m_LastUpdateWasPressEditor"})result[field]=DiagnosticField(button,field)?.ToString();return result;
        }
        public static JObject RunContracts()
        {
            checks=0;Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"inactive private Editor only");
            string folder=Path.Combine(Path.GetTempPath(),"EarthUnscripted-FL-input-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            string layout="FLManualPedals"+Guid.NewGuid().ToString("N");string previousStorage=PlayerProfile.StorageOverride;Keyboard previousKeyboard=Keyboard.current;
            InputDevice device=null;Keyboard keyboard=null;GameObject root=null;var report=new JObject{["status"]="running",["fixtureFolder"]=folder,["nativeManualDrivingTested"]=false,["physicalHardwareTested"]=false,["scope"]="Inactive actual InputSystem and private synthetic profile contracts only; no hardware/native manual driving/UI render acceptance."};
            object fixtureInputManager=null;PropertyInfo fixturePlayerModeProperty=null;bool priorFixturePlayerMode=false,fixturePlayerModeChanged=false;
            var diagnosticFrames=new JArray();report["inputFrameDiagnostics"]=diagnosticFrames;Debug.Log("FL INPUT DIAGNOSTIC FOLDER "+folder);
            try
            {
                fixtureInputManager=typeof(InputSystem).GetField("s_Manager",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(null);
                fixturePlayerModeProperty=fixtureInputManager?.GetType().GetProperty("runPlayerUpdatesInEditMode",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                Need(fixtureInputManager!=null&&fixturePlayerModeProperty!=null&&fixturePlayerModeProperty.PropertyType==typeof(bool),"installed package player-update test mode available");
                priorFixturePlayerMode=(bool)fixturePlayerModeProperty.GetValue(fixtureInputManager);
                report["fixturePlayerModeBefore"]=priorFixturePlayerMode;report["unchangedInputSettingsUpdateMode"]=InputSystem.settings.updateMode.ToString();
                fixturePlayerModeProperty.SetValue(fixtureInputManager,true);fixturePlayerModeChanged=true;
                report["fixturePlayerModeEnabled"]=(bool)fixturePlayerModeProperty.GetValue(fixtureInputManager);
                string controls="{\"name\":\""+layout+"\",\"format\":\"FLPD\",\"controls\":[";
                string[] axes={"steer","gas","brake","clutch"};
                for(int i=0;i<4;i++)controls+=(i==0?"":",")+"{\"name\":\""+axes[i]+"\",\"layout\":\"Axis\",\"format\":\"FLT\",\"offset\":"+(i*4)+"}";
                string[] buttons={"up","down","start","gearR","gearN","gear1","gear2","gear3","gear4","gear5","gear6"};
                for(int i=0;i<buttons.Length;i++)controls+=",{\"name\":\""+buttons[i]+"\",\"layout\":\"Button\",\"format\":\"BIT\",\"offset\":16,\"bit\":"+i+"}";
                controls+="]}";InputSystem.RegisterLayout(controls);device=InputSystem.AddDevice(layout);keyboard=InputSystem.AddDevice<Keyboard>("FLManualKeyboard");
                root=new GameObject("FL owned manual input fixture");var input=root.AddComponent<DriverInput>();input.VerificationInput=true;input.VerificationKeyboard=keyboard;input.VerificationPad=null;
                var p=new PlayerProfile{wheelEnabled=true,transmissionMode=2,steerPath=device["steer"].path,gasPath=device["gas"].path,brakePath=device["brake"].path,clutchPath=device["clutch"].path,gasRest=-1,gasFull=1,brakeRest=-1,brakeFull=1,clutchRest=-1,clutchFull=1,shiftUpPath=device["up"].path,shiftDownPath=device["down"].path,engineStartPath=device["start"].path};input.Profile=p;
                var update=typeof(DriverInput).GetMethod("Update",BindingFlags.NonPublic|BindingFlags.Instance);Need(update!=null,"ordinary Update path exists");
                void Frame(PedalState state,params Key[] keys)
                {
                    var before=DiagnosticUpdateState();int oldGear=input.SelectedGear;
                    InputSystem.QueueStateEvent(device,state);InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));InputSystem.Update();
                    var afterSystem=DiagnosticUpdateState();
                    Need((InputState.currentUpdateType&InputUpdateType.Editor)==0,"synthetic frame uses player input update, not Editor edge-counter domain");update.Invoke(input,null);
                    diagnosticFrames.Add(new JObject{["frame"]=diagnosticFrames.Count,["queuedButtons"]=state.buttons,["queuedSteer"]=state.steer,["queuedGas"]=state.gas,["queuedBrake"]=state.brake,["queuedClutch"]=state.clutch,["queuedKeys"]=new JArray(Array.ConvertAll(keys,k=>k.ToString())),["beforeSystemUpdate"]=before,["afterSystemUpdate"]=afterSystem,["afterOrdinaryDriverUpdate"]=DiagnosticUpdateState(),["oldGear"]=oldGear,["selectedGear"]=input.SelectedGear,["mode"]=input.SelectedTransmissionMode,["hPatternEnabled"]=p.hPatternEnabled,["calibrating"]=input.Calibrating,["inputStatus"]=input.TransmissionInputStatus,["clutchPedal"]=input.ClutchPedal,["upPath"]=p.shiftUpPath,["downPath"]=p.shiftDownPath,["up"]=DiagnosticButton(device,"up"),["down"]=DiagnosticButton(device,"down"),["start"]=DiagnosticButton(device,"start")});
                }
                var rest=new PedalState{gas=-1,brake=-1,clutch=-1};Frame(rest);
                Need(input.SelectedTransmissionMode==2&&input.SelectedGear==0,"manual starts neutral");Near(input.ClutchPedal,0,"released calibrated clutch");Near(input.Throttle,0,"released throttle");Near(input.Brake,0,"released brake");
                var pressed=rest;pressed.clutch=1;pressed.gas=1;pressed.brake=.5f;Frame(pressed);
                Near(input.ClutchPedal,1,"pressed clutch");Near(input.Throttle,1,"pressed throttle");Near(input.Brake,.75f,"independent brake axis");
                var middle=rest;middle.clutch=0;Frame(middle);Near(input.ClutchPedal,.5f,"continuous half clutch");
                p.clutchRest=1;p.clutchFull=-1;Frame(rest);Near(input.ClutchPedal,1,"inverted clutch fully pressed");Frame(pressed);Near(input.ClutchPedal,0,"inverted clutch released");p.clutchRest=-1;p.clutchFull=1;
                p.clutchPath="";Frame(rest);Near(input.ClutchPedal,1,"unbound clutch held open");Need(input.TransmissionInputStatus.Contains("Bind"),"missing clutch visible");p.clutchPath=device["clutch"].path;
                p.clutchFull=p.clutchRest;Frame(rest);Near(input.ClutchPedal,1,"uncalibrated clutch held open");p.clutchFull=1;
                p.gasPath="";p.brakePath="";Frame(rest);Near(input.Throttle,0,"unbound gas safe zero, not synthetic half");Near(input.Brake,0,"unbound brake safe zero");p.gasPath=device["gas"].path;p.brakePath=device["brake"].path;
                Frame(rest);var up=rest;up.buttons=1;Frame(up);Need(input.SelectedGear==1,"mapped paddle shift up");Frame(up);Need(input.SelectedGear==1,"held paddle does not repeat");Frame(rest);Frame(up);Need(input.SelectedGear==2,"second paddle edge");Frame(rest);var down=rest;down.buttons=2;Frame(down);Need(input.SelectedGear==1,"mapped shift down");
                Frame(rest);var conflict=rest;conflict.buttons=3;Frame(conflict);Need(input.SelectedGear==1,"simultaneous paddles hold current gear");
                var start=rest;start.buttons=4;Frame(start);Need(input.StartEngineHeld,"mapped starter held");Frame(rest);Need(!input.StartEngineHeld,"starter release");
                p.hPatternEnabled=true;for(int i=0;i<8;i++)p.hPatternGearPaths[i]=device[buttons[i+3]].path;
                Frame(rest);Need(input.SelectedGear==0,"H pattern no held position is neutral");var gear3=rest;gear3.buttons=1u<<7;Frame(gear3);Need(input.SelectedGear==3,"held third gear");Frame(gear3);Need(input.SelectedGear==3,"H position remains held");
                var bad=gear3;bad.buttons|=1u<<6;Frame(bad);Need(input.SelectedGear==0,"conflicting H positions neutral");var six=rest;six.buttons=1u<<10;Frame(six);Need(input.SelectedGear==6,"sixth gear request retained for car availability gate");p.hPatternEnabled=false;
                p.transmissionMode=1;Frame(rest);Need(input.SelectedTransmissionMode==1&&input.SelectedGear==0,"semi-auto independent mode");p.transmissionMode=0;Frame(rest);Need(input.SelectedTransmissionMode==0,"automatic remains default-selectable");
                p.wheelEnabled=false;p.transmissionMode=2;Frame(rest,Key.LeftShift);Near(input.ClutchPedal,1,"keyboard clutch pressed");Frame(rest);Near(input.ClutchPedal,0,"keyboard clutch released");Frame(rest,Key.RightBracket);Need(input.SelectedGear==1,"keyboard shift up");Frame(rest);Frame(rest,Key.N);Need(input.SelectedGear==0,"keyboard neutral");Frame(rest,Key.I);Need(input.StartEngineHeld,"keyboard starter hold");
                p.wheelEnabled=true;p.transmissionMode=2;p.steerPath="/FLMissingWheel/steer";Frame(rest);Near(input.ClutchPedal,1,"disconnected wheel clutch safe open");Near(input.Throttle,0,"disconnected wheel gas safe zero");Near(input.Brake,0,"disconnected wheel brake safe zero");Need(input.TransmissionInputStatus.Contains("disconnected"),"disconnect visible");
                var pedals=new Core.AutomaticPedals();pedals.TickExplicit(.4f,.6f,false);Near(pedals.Power,.4f,"heel-toe gas remains independent");Near(pedals.Brake,.6f,"heel-toe service brake remains independent");Need(!pedals.Reverse,"forward explicit gear");pedals.TickExplicit(.7f,.2f,true);Near(pedals.Power,-.7f,"reverse gear chooses power sign");Near(pedals.Brake,.2f,"reverse service brake remains brake");
                p.credits=6789;p.careerName="FL synthetic preserved career";p.bestLap=123.25f;p.garage.Active.engine=2;p.garage.Active.brakes=1;p.rewardedEvents.Add("FL-preserved-reward");string carId=p.garage.Active.id;
                p.clutchPath=device["clutch"].path;p.clutchRest=1;p.clutchFull=-1;p.hPatternEnabled=true;p.transmissionMode=2;
                PlayerProfile.StorageOverride=Path.Combine(folder,"synthetic-profile.json");Need(p.Save(),"private profile save");var loaded=PlayerProfile.Load();Need(!loaded.LoadBlocked&&loaded.transmissionMode==2&&loaded.hPatternEnabled&&loaded.clutchPath==p.clutchPath,"transmission preferences round trip");Near(loaded.clutchRest,1,"clutch rest persists");Near(loaded.clutchFull,-1,"clutch pressed persists");Need(loaded.credits==6789&&loaded.careerName==p.careerName&&loaded.garage.Active.id==carId&&loaded.garage.Active.engine==2&&loaded.garage.Active.brakes==1&&loaded.rewardedEvents.Contains("FL-preserved-reward"),"career credits, ownership, purchased upgrades and rewards preserved");Near(loaded.bestLap,123.25f,"personal lap preserved");Need(loaded.version==10,"additive preferences do not migrate career schema");
                var legacy=JObject.Parse(File.ReadAllText(PlayerProfile.StorageOverride));foreach(string field in new[]{"transmissionMode","clutchPath","clutchRest","clutchFull","shiftUpPath","shiftDownPath","engineStartPath","hPatternEnabled","hPatternGearPaths"})legacy.Remove(field);File.WriteAllText(PlayerProfile.StorageOverride,legacy.ToString());loaded=PlayerProfile.Load();Need(!loaded.LoadBlocked&&loaded.transmissionMode==0&&!loaded.hPatternEnabled&&loaded.hPatternGearPaths.Length==8,"legacy profile defaults automatic without new fields");Near(loaded.clutchRest,1,"legacy released endpoint default");Near(loaded.clutchFull,-1,"legacy pressed endpoint default");Need(loaded.credits==6789&&loaded.garage.Active.id==carId&&loaded.garage.Active.engine==2,"legacy career ownership survives additive defaults");
                report["status"]="passed";report["checks"]=checks;report["syntheticProfilePreserved"]=true;
            }
            catch(Exception e){report["status"]="failed";report["error"]=e.ToString();report["checks"]=checks;throw;}
            finally
            {
                if(fixturePlayerModeChanged){fixturePlayerModeProperty.SetValue(fixtureInputManager,priorFixturePlayerMode);report["fixturePlayerModeRestored"]=(bool)fixturePlayerModeProperty.GetValue(fixtureInputManager)==priorFixturePlayerMode;}
                PlayerProfile.StorageOverride=previousStorage;if(root)UnityEngine.Object.DestroyImmediate(root);if(device!=null&&device.added)InputSystem.RemoveDevice(device);if(keyboard!=null&&keyboard.added)InputSystem.RemoveDevice(keyboard);InputSystem.RemoveLayout(layout);if(previousKeyboard!=null&&previousKeyboard.added)previousKeyboard.MakeCurrent();
                File.WriteAllText(Path.Combine(folder,"result.json"),report.ToString());
            }
            report["scope"]="Actual inactive InputSystem device/state to ordinary DriverInput.Update and synthetic profile round-trip only. No physical wheel, native manual lap, car/clutch physics or UI render acceptance.";return report;
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedManualPedalReceipt");string output=at>=0&&at+1<args.Length?args[at+1]:Path.Combine(Path.GetTempPath(),"FL-manual-pedal-"+Guid.NewGuid().ToString("N")+".json");
            if(!Path.IsPathRooted(output)||File.Exists(output))throw new InvalidOperationException("Fresh absolute receipt required");int code=1;JObject report;
            try{report=RunContracts();code=0;}catch(Exception e){report=new JObject{["status"]="failed",["error"]=e.ToString()};Debug.LogException(e);}File.WriteAllText(output,report.ToString());EditorApplication.Exit(code);
        }
    }
}
