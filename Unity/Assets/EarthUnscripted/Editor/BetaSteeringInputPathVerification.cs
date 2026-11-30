using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted.Editor
{
    // Editor-only causal regression. No session, car, career, synthetic input fields,
    // time seeds or processor/settings changes. The native proof remains separate.
    public static class BetaSteeringInputPathVerification
    {
        public static void Batch()
        {
            try{Run();EditorApplication.Exit(0);}
            catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }
        public static void Run()
        {
            string output=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSteeringInputPath-"+Guid.NewGuid().ToString("N"));
            var samples=new JArray();var disabled=new List<InputDevice>();
            GameObject root=null;Gamepad pad=null;Gamepad previous=Gamepad.current;int exit=1;string failure=null;
            try
            {
                Require(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>()&&
                    !UnityEngine.Object.FindAnyObjectByType<DriverInput>(),"Isolated Editor verification requires no active session or driver");
                Directory.CreateDirectory(output);
                float min=InputSystem.settings.defaultDeadzoneMin,max=InputSystem.settings.defaultDeadzoneMax;
                Require(Mathf.Abs(min-.125f)<.000001f&&Mathf.Abs(max-.925f)<.000001f,"Normal installed deadzone defaults .125/.925 remain unchanged");
                foreach(var d in InputSystem.devices.ToArray())
                    if(d.enabled&&(d is Keyboard||d is Mouse||d is Gamepad)){disabled.Add(d);InputSystem.DisableDevice(d);}
                root=new GameObject("Owned steering input pathway verification");
                var input=root.AddComponent<DriverInput>();
                Require(input.enabled&&input.Profile==null&&!input.VerificationInput,"Ordinary enabled DriverInput with no Editor input override or wheel profile");
                pad=InputSystem.AddDevice<Gamepad>("EarthUnscriptedSteeringInputPathProof");pad.MakeCurrent();
                var update=typeof(DriverInput).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic);
                Require(update!=null,"Ordinary DriverInput.Update exists");
                // Preserve both signs of the failed .22 command, then exercise modest
                // commands that clear both existing deadzones, each followed by release.
                foreach(float command in new[]{0f,.22f,0f,-.22f,0f,BetaSteeringAlignmentVerification.ProofStick,0f,-BetaSteeringAlignmentVerification.ProofStick,0f})
                {
                    pad.MakeCurrent();
                    InputSystem.QueueStateEvent(pad,new GamepadState{leftStick=new Vector2(command,0),leftTrigger=1}.WithButton(GamepadButton.South));
                    InputSystem.Update();update.Invoke(input,null);
                    float raw=pad.leftStick.x.ReadUnprocessedValue(),processed=pad.leftStick.x.ReadValue();
                    float magnitude=Mathf.Abs(command);
                    float expectedProcessed=magnitude<=min?0:magnitude>=max?Mathf.Sign(command):Mathf.Sign(command)*(magnitude-min)/(max-min);
                    float mapped=Mathf.Abs(expectedProcessed)<=.12f?0:Mathf.Sign(expectedProcessed)*(Mathf.Abs(expectedProcessed)-.12f)/.88f;
                    float expectedActual=Mathf.Abs(mapped)>.01f?mapped:0;
                    samples.Add(new JObject{["commandStick"]=command,["rawStick"]=raw,["processedStick"]=processed,
                        ["expectedProcessedStick"]=expectedProcessed,["actualDriverSteer"]=input.Steer,["expectedDriverSteer"]=expectedActual,
                        ["defaultDeadzoneMin"]=min,["defaultDeadzoneMax"]=max,["deviceId"]=pad.deviceId});
                    Require(Gamepad.current==pad&&!InputSystem.devices.Any(d=>d!=pad&&d.enabled&&(d is Gamepad||d is Keyboard||d is Mouse)),"No competing input device");
                    Require(Mathf.Abs(raw-command)<.0001f,"Raw queued command observed");
                    Require(Mathf.Abs(processed-expectedProcessed)<.0001f,"InputSystem processed x matches independent axis-deadzone oracle");
                    Require(Mathf.Abs(input.Steer-expectedActual)<.0001f,"Ordinary DriverInput.Update matches independent second-deadzone oracle");
                    Require(input.Throttle==0&&Mathf.Abs(input.Brake-1)<.0001f&&Mathf.Abs(input.Handbrake-1)<.0001f,"Ordinary pedal and handbrake mapping observed");
                    if(Mathf.Abs(Mathf.Abs(command)-.22f)<.0001f)
                        Require(Mathf.Abs(processed-command)>.1f&&Mathf.Abs(processed)<.12f&&input.Steer==0,"Prior .22 failure caused by processed/raw mismatch and second deadzone");
                    else if(command!=0)
                        Require(Mathf.Abs(command)<=.4f&&input.Steer*command>0&&Mathf.Abs(input.Steer)>.01f,"Bounded modest command clears ordinary deadzones with correct sign");
                    else Require(raw==0&&processed==0&&input.Steer==0,"Release reaches exact zero through ordinary pathway");
                }
                Require(InputSystem.settings.defaultDeadzoneMin==min&&InputSystem.settings.defaultDeadzoneMax==max,"InputSystem deadzone settings unchanged");
                exit=0;
            }
            catch(Exception e){failure=e.ToString();Debug.LogError(failure);}
            finally
            {
                if(root)UnityEngine.Object.DestroyImmediate(root);
                if(pad!=null&&pad.added)InputSystem.RemoveDevice(pad);
                foreach(var d in disabled)if(d.added)InputSystem.EnableDevice(d);
                if(previous!=null&&previous.added)previous.MakeCurrent();
                if(Directory.Exists(output))File.WriteAllText(Path.Combine(output,"result.json"),new JObject{
                    ["passed"]=exit==0,["failure"]=failure,["samples"]=samples,
                    ["scope"]="Editor actual InputSystem.QueueStateEvent/Update to ordinary DriverInput.Update causal regression only; native elapsed wheel proof remains required"}.ToString());
                Debug.Log("Steering input pathway verification "+(exit==0?"PASS":"FAIL")+" "+output);

            }
            if(exit!=0)throw new InvalidOperationException("Steering input pathway failed: "+failure);
        }
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    }
}
