using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
namespace EarthUnscriptedAudioDeviceTests
{
    // Unsafe is restricted to this unreferenced Editor-only assembly. Project/runtime setting stays false.
    public static class DeviceCommandProbe
    {
        [Serializable] public sealed class Report {public string status="passed",scope="Virtual USB DualSense command serialization only, not connected hardware/HD haptics acceptance";public int checks,commands,rightHigh,rightLow,leftHigh,leftLow;}
        public static unsafe string Run()
        {
            var r=new Report();void Need(bool ok,string why){r.checks++;if(!ok)throw new InvalidOperationException("GT virtual USB: "+why);}
            DualSenseGamepadHID pad=null;int onlyVirtualId=-1;byte[] last=null;
            InputDeviceCommandDelegate capture=(device,command)=>
            {
                // Never handle another device's command, especially a connected real controller.
                if(device.deviceId!=onlyVirtualId)return null;
                if(command->type==new FourCC('H','I','D','O'))
                {
                    int n=command->sizeInBytes-InputDeviceCommand.BaseCommandSize;last=new byte[n];byte* source=(byte*)command+InputDeviceCommand.BaseCommandSize;for(int i=0;i<n;i++)last[i]=source[i];r.commands++;
                }
                return 1;
            };
            try
            {
                var device=InputSystem.AddDevice(new InputDeviceDescription{interfaceName="HID",manufacturer="Sony Interactive Entertainment",product="GT isolated virtual DualSense",capabilities="{\"vendorId\":1356,\"productId\":3302,\"usagePage\":1,\"usage\":5,\"inputReportSize\":64,\"outputReportSize\":48}"});
                pad=device as DualSenseGamepadHID;Need(pad!=null&&!pad.native,"actual known DualSense HID layout on explicitly virtual device");onlyVirtualId=pad.deviceId;InputSystem.onDeviceCommand+=capture;
                pad.SetMotorSpeeds(.2f,.8f);Need(last!=null&&last.Length==48&&last[0]==2,"actual USB report ID2 and48byte output payload");Need((last[1]&3)==3,"rumble enabled and HD haptics disabled by installed1.20.1 package");r.rightHigh=last[3];r.rightLow=last[4];Need(Math.Abs(r.rightHigh-204)<=1&&Math.Abs(r.rightLow-51)<=1,"high/right versus low/left actual serialized motor order");
                pad.SetMotorSpeeds(.8f,.2f);r.leftHigh=last[3];r.leftLow=last[4];Need(Math.Abs(r.leftHigh-51)<=1&&Math.Abs(r.leftLow-204)<=1,"actual reverse directional ordering");
                pad.PauseHaptics();Need(last[3]==0&&last[4]==0,"pause sends zero motor channels");pad.ResumeHaptics();Need(last[4]>last[3],"resume restores virtual left bias");pad.ResetHaptics();Need(last[3]==0&&last[4]==0,"reset explicitly sends zero channels");Need(r.commands>=5,"real virtual device output path exercised");return JsonUtility.ToJson(r,true);
            }
            finally
            {
                if(pad!=null){try{pad.ResetHaptics();}finally{InputSystem.onDeviceCommand-=capture;InputSystem.RemoveDevice(pad);}}
                else InputSystem.onDeviceCommand-=capture;
            }
        }
    }
}
