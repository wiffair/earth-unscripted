using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Geometry only: a steered tyre frame on its actual support plane.
    /// Does not select contacts, move bodies, or change suspension forces.</summary>
    public static class TyreContactFrame
    {
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool FiniteVector(Vector3 value) => Finite(value.x)&&Finite(value.y)&&Finite(value.z);
        static bool TryUnit(Vector3 value, out Vector3 unit)
        {
            unit=Vector3.zero;
            if(!FiniteVector(value))return false;
            // Scale before taking length so finite large inputs cannot overflow.
            float scale=Mathf.Max(Mathf.Abs(value.x),Mathf.Max(Mathf.Abs(value.y),Mathf.Abs(value.z)));
            if(scale<1e-6f)return false;
            var scaled=value/scale;
            unit=scaled/Mathf.Sqrt(Vector3.Dot(scaled,scaled));
            return true;
        }
        public static bool TryCreate(Vector3 contactNormal,Vector3 steeredForward,Vector3 steeredRight,
            out Vector3 normal,out Vector3 forward,out Vector3 right)
        {
            normal=forward=right=Vector3.zero;
            if(!FiniteVector(steeredForward)||!FiniteVector(steeredRight)||!TryUnit(contactNormal,out var n))return false;
            Vector3 f;
            bool hasForward=TryUnit(steeredForward,out var sourceForward);
            var projected=hasForward?sourceForward-n*Vector3.Dot(sourceForward,n):Vector3.zero;
            if(projected.sqrMagnitude>1e-8f&&TryUnit(projected,out f))
            {
                if(!TryUnit(Vector3.Cross(n,f),out right))return false;
            }
            else
            {
                // Forward parallel to normal: preserve the projected right's
                // orientation instead of choosing an arbitrary world direction.
                if(!TryUnit(steeredRight,out var sourceRight))return false;
                var projectedRight=sourceRight-n*Vector3.Dot(sourceRight,n);
                if(projectedRight.sqrMagnitude<=1e-8f||!TryUnit(projectedRight,out right))return false;
                if(!TryUnit(Vector3.Cross(right,n),out f))return false;
            }
            // Re-cross to remove residual float projection error.
            if(!TryUnit(Vector3.Cross(right,n),out forward)){right=Vector3.zero;return false;}
            normal=n;return true;
        }
        public static float NormalLoad(Vector3 suspensionAxis,float strutForce,Vector3 contactNormal)
        {
            if(!Finite(strutForce)||strutForce<=0||!TryUnit(suspensionAxis,out var axis)||!TryUnit(contactNormal,out var normal))return 0;
            // Only the compressive component of existing strut support supplies
            // this tyre budget. This excludes native collider solver impulses.
            return strutForce*Mathf.Clamp01(Vector3.Dot(axis,normal));
        }
    }
}
