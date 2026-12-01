using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class HADeveloperSupportDropContracts
    {
        static int checks;
        static void Need(bool ok,string message){checks++;if(!ok)throw new InvalidOperationException("HA support guard: "+message);}
        static bool Sample(DeveloperSupportDropGuard guard,double time,Vector3 position,bool supported,int wheel=0,float load=3500)
        {
            var grounded=new bool[4];var loads=new float[4];var contacts=new Vector3[4];grounded[wheel]=supported;loads[wheel]=load;contacts[wheel]=position-Vector3.up*.6f;
            return guard.Observe(time,position,grounded,loads,contacts);
        }
        public static JObject RunContracts()
        {
            checks=0;
            // Datum translation must not change classification. A supported 180m descent is legitimate.
            foreach(float datum in new[]{-750f,0f,140f})
            {
                var road=new DeveloperSupportDropGuard();for(int i=0;i<=600;i++){double t=i*.01;var p=new Vector3(i*.6f,datum-i*.3f,10);Need(!Sample(road,t,p,true,i%4),"actual one-wheel loaded downhill support never fails at any datum");}Need(road.HasReference&&Mathf.Abs(road.LastSupportedPosition.y-(datum-180))<.001f,"fresh actual support follows grade instead of global altitude");
                var jump=new DeveloperSupportDropGuard();Sample(jump,0,new Vector3(0,datum,0),true);for(int i=1;i<80;i++){float t=i*.01f;Need(!Sample(jump,t,new Vector3(t*30,datum+3*t-4.905f*t*t,0),false),"short ordinary airborne arc does not fail");}Need(!Sample(jump,.8,new Vector3(24,datum-1,0),true,3),"actual landing on lower road resets reference");Need(jump.UnsupportedSeconds==0,"landing cancels unsupported interval");
                var fall=new DeveloperSupportDropGuard();Sample(fall,0,new Vector3(0,datum,0),true,2);double failedAt=0;for(int i=1;i<=400;i++){double t=i*.01;bool failed=Sample(fall,t,new Vector3((float)t*20,datum-(float)(4.905*t*t),0),false);if(failed){failedAt=t;break;}}Need(failedAt>2.47&&failedAt<2.5,"30m genuine unsupported freefall stops promptly and independently of datum");Need(fall.LastSupportedWheelMask==4&&fall.LastSupportLoadN==3500&&Mathf.Abs(fall.LastContactPoint.y-(datum-.6f))<.001f,"failure retains actual support witness");
            }
            // Two supported levels are legitimate, even when route projection/nearby bridge differs.
            var levels=new DeveloperSupportDropGuard();Sample(levels,0,new Vector3(0,65,0),true);Need(!Sample(levels,2,new Vector3(20,-25,0),true),"actual supported lower bridge/tunnel level is legitimate");Need(!Sample(levels,3,new Vector3(30,-28,0),false),"short unsupported interval uses newly loaded lower level");
            var distant=new DeveloperSupportDropGuard();Sample(distant,0,Vector3.zero,true);Need(!Sample(distant,3,new Vector3(301,-60,0),false)&&!distant.HasReference,"distant support cannot establish a failure");Need(!Sample(distant,4,new Vector3(0,-80,0),false),"returning near discarded support does not revive stale inference");
            var stale=new DeveloperSupportDropGuard();Sample(stale,0,Vector3.zero,true);Need(!Sample(stale,13,new Vector3(0,-60,0),false)&&!stale.HasReference,"stale last support cannot establish a failure");
            var noSupport=new DeveloperSupportDropGuard();Need(!Sample(noSupport,0,new Vector3(0,-600,0),false),"spawn altitude without loaded contacts proves no failure");Need(!Sample(noSupport,3,new Vector3(0,-700,0),true,0,0)&&!noSupport.HasReference,"grounded ray with no positive physical load establishes no support");
            var zeroLoad=new DeveloperSupportDropGuard();Sample(zeroLoad,0,Vector3.zero,true);Need(Sample(zeroLoad,3,new Vector3(0,-45,0),true,0,0),"a stale grounded flag with zero physical load cannot mask real unsupported fall");
            var badContact=new DeveloperSupportDropGuard();var grounded=new[]{true,false,false,false};var loads=new[]{3500f,0,0,0};var contacts=new[]{new Vector3(float.NaN,0,0),Vector3.zero,Vector3.zero,Vector3.zero};Need(!badContact.Observe(0,Vector3.zero,grounded,loads,contacts)&&!badContact.HasReference,"nonfinite contact establishes no actual support");
            return new JObject{["status"]="passed",["checks"]=checks,["scope"]="Production pure contact-relative classification: negative datum/grade, actual supported bridge levels, ordinary short jump, freefall, one-wheel load, zero load, stale/distant reference. Does not prove native stop/pause/knowledge/recovery integration."};
        }
        public static void Run()
        {
            int exit=1;JObject result;try{result=RunContracts();exit=0;}catch(Exception error){result=new JObject{["status"]="failed",["checks"]=checks,["error"]=error.ToString()};Debug.LogException(error);}var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedHAReport");string path=at>=0&&at+1<args.Length?args[at+1]:Path.Combine(Path.GetTempPath(),"earth33-HA-support-drop-result.json");File.WriteAllText(path,result.ToString());Debug.Log("HA SUPPORT DROP "+result["status"]+" checks="+checks);EditorApplication.Exit(exit);
        }
    }
}
