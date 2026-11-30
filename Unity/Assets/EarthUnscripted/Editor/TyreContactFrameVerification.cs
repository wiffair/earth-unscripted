using System;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Run by root in a disposable Unity checkout, after the native
    /// benchmark. Geometry/API checks, not a native braking measurement.</summary>
    public static class TyreContactFrameVerification
    {
        static int checks;
        static void Check(bool value,string name){if(!value)throw new Exception("TYRE CONTACT FRAME FAIL: "+name);checks++;}
        static void Near(Vector3 actual,Vector3 expected,string name)=>Check((actual-expected).magnitude<2e-4f,name);
        static void Frame(Vector3 n,Vector3 f,Vector3 r,string name)
        {
            Check(TyreContactFrame.TryCreate(n,f,r,out var normal,out var forward,out var right),name+" creates");
            Check(Mathf.Abs(forward.magnitude-1)<2e-5f&&Mathf.Abs(right.magnitude-1)<2e-5f&&Mathf.Abs(normal.magnitude-1)<2e-5f,name+" unit");
            Check(Mathf.Abs(Vector3.Dot(forward,right))<2e-5f&&Mathf.Abs(Vector3.Dot(forward,normal))<2e-5f&&Mathf.Abs(Vector3.Dot(right,normal))<2e-5f,name+" orthogonal");
            Near(Vector3.Cross(normal,forward),right,name+" handedness");
            // Same existing scalar cap; orthonormal reconstruction preserves it.
            var scalar=Vector2.ClampMagnitude(new Vector2(5000,-8500),3000*1.05f*.62f);
            var force=right*scalar.x+forward*scalar.y;
            Check(Mathf.Abs(Vector3.Dot(force,normal))<.003f,name+" force tangent");
            Check(force.magnitude<=3000*1.05f*.62f+.003f,name+" unchanged combined cap");
        }
        [MenuItem("Earth Unscripted/Verification/Tyre Contact Frame")]
        public static void Run()
        {
            checks=0;
            Frame(Vector3.up,Vector3.forward,Vector3.right,"flat");
            TyreContactFrame.TryCreate(Vector3.up,Vector3.forward,Vector3.right,out _,out var flatForward,out var flatRight);
            Near(flatForward,Vector3.forward,"flat forward identity");Near(flatRight,Vector3.right,"flat right identity");
            foreach(float pitch in new[]{-25f,-10f,0f,10f,25f})
            foreach(float bank in new[]{-20f,0f,20f})
            foreach(float steer in new[]{-30f,0f,30f})
            {
                var body=Quaternion.Euler(pitch,0,bank);
                var turn=Quaternion.AngleAxis(steer,body*Vector3.up);
                var f=turn*(body*Vector3.forward);var r=turn*(body*Vector3.right);
                string label=$"pitch={pitch} bank={bank} steer={steer}";
                Frame(Vector3.up,f,r,label);
                var q=Quaternion.Euler(37,113,-29);
                Check(TyreContactFrame.TryCreate(Vector3.up,f,r,out _,out var f1,out var r1),label+" reference");
                Check(TyreContactFrame.TryCreate(q*Vector3.up,q*f,q*r,out _,out var f2,out var r2),label+" rotated");
                Near(f2,q*f1,label+" rotation forward");Near(r2,q*r1,label+" rotation right");
            }
            foreach(float steer in new[]{-30f,30f})
            {
                var q=Quaternion.AngleAxis(steer,Vector3.up);
                TyreContactFrame.TryCreate(Vector3.up,q*Vector3.forward,q*Vector3.right,out _,out var f,out var r);
                Check(Mathf.Sign(f.x)==Mathf.Sign(steer),"steer sign "+steer);
                Near(f,q*Vector3.forward,"steered forward preserved");Near(r,q*Vector3.right,"steered right preserved");
            }
            Check(TyreContactFrame.TryCreate(Vector3.up,Vector3.up,Vector3.right,out _,out var fallback,out _),"parallel forward fallback");
            Near(fallback,Vector3.forward,"fallback preserves orientation");
            Check(!TyreContactFrame.TryCreate(Vector3.up,Vector3.up,Vector3.up,out _,out _,out _),"both axes degenerate refuses");
            foreach(var n in new[]{Vector3.zero,new Vector3(float.NaN,1,0),new Vector3(float.PositiveInfinity,0,0),Vector3.up*1e-9f})
                Check(!TyreContactFrame.TryCreate(n,Vector3.forward,Vector3.right,out _,out _,out _),"invalid normal refuses");
            foreach(var bad in new[]{new Vector3(float.NaN,0,0),new Vector3(0,float.PositiveInfinity,0)})
            {
                Check(!TyreContactFrame.TryCreate(Vector3.up,bad,Vector3.right,out _,out _,out _),"nonfinite forward refuses valid right");
                Check(!TyreContactFrame.TryCreate(Vector3.up,Vector3.forward,bad,out _,out _,out _),"nonfinite right refuses valid forward");
            }
            Frame(Vector3.up*float.MaxValue,Vector3.forward*float.MaxValue,Vector3.right*float.MaxValue,"large finite inputs");
            foreach(float angle in new[]{0f,10f,45f,89f,100f,180f})
            {
                var axis=Quaternion.AngleAxis(angle,Vector3.right)*Vector3.up;
                float load=TyreContactFrame.NormalLoad(axis,3000,Vector3.up);
                Check(load>=0&&load<=3000,"projected load bounded "+angle);
                Check(Mathf.Abs(load-3000*Mathf.Max(0,Mathf.Cos(angle*Mathf.Deg2Rad)))<.001f,"projected load formula "+angle);
            }
            Check(TyreContactFrame.NormalLoad(Vector3.up,3000,Vector3.up)==3000,"builtin normal budget identity");
            foreach(float load in new[]{-1f,float.NaN,float.PositiveInfinity})Check(TyreContactFrame.NormalLoad(Vector3.up,load,Vector3.up)==0,"invalid load refuses");
            // Real Unity GetPointVelocity at the SAME contact point, including
            // angular support velocity. No physics stepping/teleports here.
            var support=new GameObject("Disposable tyre support velocity API check");
            var car=new GameObject("Disposable tyre body velocity API check");
            try
            {
                var ground=support.AddComponent<Rigidbody>();var body=car.AddComponent<Rigidbody>();
                ground.useGravity=body.useGravity=false;
                ground.linearVelocity=body.linearVelocity=new Vector3(5,0,2);
                ground.angularVelocity=body.angularVelocity=new Vector3(0,.5f,0);
                var point=new Vector3(2,0,3);
                var relative=body.GetPointVelocity(point)-ground.GetPointVelocity(point);
                Near(relative,Vector3.zero,"moving rotating support cancels contact velocity");
                Check(ground.GetPointVelocity(point).magnitude>1,"moving support is nontrivial");
            }
            finally{UnityEngine.Object.DestroyImmediate(car);UnityEngine.Object.DestroyImmediate(support);}
            Debug.Log("TYRE CONTACT FRAME PASS "+checks+" geometry/API checks; native behavior not measured");
        }
    }
}
