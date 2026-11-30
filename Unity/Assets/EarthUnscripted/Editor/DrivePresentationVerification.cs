using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class DrivePresentationVerification
    {
        const BindingFlags Access=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly Type State=typeof(GameSession).Assembly.GetType("EarthUnscripted.DrivePresentationState",true);
        static object New()=>Activator.CreateInstance(State,true);
        static void Call(object s,string method,params object[] args)=>State.GetMethod(method,Access).Invoke(s,args);
        static T Get<T>(object s,string property)=>(T)State.GetProperty(property,Access).GetValue(s);
        static void Check(bool ok,string why){if(!ok)throw new Exception("DRIVE PRESENTATION FAIL "+why);Debug.Log("DRIVE PRESENTATION PASS "+why);}
        [MenuItem("Earth Unscripted/Verification/Drive presentation state")]
        public static void Verify()
        {
            object a=new object(),b=new object(),s=New();Call(s,"Begin",1,0d);Call(s,"Observe",1,a);
            Call(s,"Render",0,a,1,.1d);Call(s,"Render",1,b,1,.1d);
            Check(Get<int>(s,"Submissions")==0,"stale generation and wrong camera rejected");
            Call(s,"Render",1,a,1,.1d);Call(s,"Render",1,a,1,.2d);Call(s,"Advance",1,2,.3d);
            Check(Get<int>(s,"Submissions")==1&&!Get<bool>(s,"Ready"),"duplicate frame is one submission");
            Call(s,"Render",1,a,2,.4d);Call(s,"Advance",1,2,.5d);
            Check(!Get<bool>(s,"Ready"),"second callback cannot release in same frame");
            Call(s,"Advance",0,3,.6d);Check(!Get<bool>(s,"Ready"),"stale Update rejected");
            Call(s,"Advance",1,3,.6d);Check(Get<bool>(s,"Ready"),"later Update releases two actual frames");
            Call(s,"Begin",2,1d);Call(s,"Observe",2,a);Call(s,"Render",2,a,4,1.1d);
            Call(s,"Observe",2,b);Call(s,"Render",2,a,5,1.2d);
            Check(Get<int>(s,"Submissions")==0,"camera replacement resets and rejects old camera");
            Call(s,"Advance",2,9,6d);Check(!Get<bool>(s,"Waiting")&&!Get<bool>(s,"Ready")&&Get<string>(s,"Issue").Length>0,"finite timeout fails closed");
            Call(s,"Begin",2,7d);Call(s,"Observe",2,b);Call(s,"Render",2,b,10,7.1d);Call(s,"Render",2,b,11,7.2d);Call(s,"Advance",2,12,7.3d);
            Check(Get<bool>(s,"Ready"),"retry needs fresh two frames and Update");
            Call(s,"Begin",1,8d);Check(Get<int>(s,"Generation")==2&&Get<bool>(s,"Ready"),"stale Begin rejected");
            Call(s,"Suspend");Check(!Get<bool>(s,"Ready")&&!Get<bool>(s,"Waiting"),"disable invalidates observation");
            Call(s,"Begin",3,9d);Call(s,"Bypass",3,9.1d,"Headless null graphics bypass; no render confirmed");
            Check(Get<bool>(s,"Ready")&&Get<int>(s,"Submissions")==0&&Get<string>(s,"Issue").Contains("no render confirmed"),"headless bypass never claims render");
            Call(s,"Dispose");Call(s,"Begin",4,10d);Call(s,"Render",4,b,20,10.1d);
            Check(Get<bool>(s,"Disposed")&&!Get<bool>(s,"Ready")&&Get<int>(s,"Submissions")==0,"disposed state cannot rearm");
        }
        public static void Run()=>Verify();
        public static void RunBatch(){try{Verify();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
    }
}
