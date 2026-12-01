using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        internal bool HasBenchmarkRepairableDamage()
        {
            if(Damage>0||Visual&&Visual.RecordedDents.Count>0)return true;
            if(physicalState!=null)foreach(var t in physicalState.tyres)if(t.punctured||t.gasFraction<1)return true;
            return false;
        }
        internal JObject CaptureBenchmarkDamageState()
        {
            if(!Body||!PhysicalModelActive||model!=0||float.IsNaN(Damage)||float.IsInfinity(Damage)||Damage<0||Damage>100)throw new InvalidOperationException("Invalid actual Brook damage state");
            physicalState.Validate(false);
            return new JObject{["bodyDamage"]=Damage,["visualDents"]=Visual?JArray.FromObject(Visual.RecordedDents):new JArray(),["visualDamageRevision"]=Visual?Visual.DamageRevision:0,["physicalState"]=JObject.FromObject(physicalState),["preserved"]=CaptureBenchmarkPreservedState()};
        }
        internal JObject CaptureBenchmarkPreservedState()
        {
            var tyres=JObject.FromObject(physicalState);foreach(JObject t in (JArray)tyres["tyres"]){t.Remove("punctured");t.Remove("gasFraction");t.Remove("GaugePressureKpa");}
            JArray V(Vector3 v){if(!BenchmarkDamageFinite(v.x)||!BenchmarkDamageFinite(v.y)||!BenchmarkDamageFinite(v.z))throw new InvalidOperationException("Nonfinite actual body state");return new JArray(v.x,v.y,v.z);}
            JArray Q(Quaternion q){if(!BenchmarkDamageFinite(q.x)||!BenchmarkDamageFinite(q.y)||!BenchmarkDamageFinite(q.z)||!BenchmarkDamageFinite(q.w))throw new InvalidOperationException("Nonfinite actual body rotation");return new JArray(q.x,q.y,q.z,q.w);}
            var snapshot=new JObject{["actualSteering"]=Steering,["isKinematic"]=Body.isKinematic,["useGravity"]=Body.useGravity,["constraints"]=Body.constraints.ToString(),["position"]=V(Body.position),["rotation"]=Q(Body.rotation),["velocity"]=V(Body.linearVelocity),["angularVelocity"]=V(Body.angularVelocity),["mass"]=Body.mass,["centerOfMass"]=V(Body.centerOfMass),["inertiaTensor"]=V(Body.inertiaTensor),["inertiaRotation"]=Q(Body.inertiaTensorRotation),["linearDamping"]=Body.linearDamping,["angularDamping"]=Body.angularDamping,["automaticInertia"]=Body.automaticInertiaTensor,["setupIdentity"]=PhysicalSetupIdentity,["motion"]=JObject.FromObject(physicalMotion),["tyreThermalWearSpecification"]=tyres,["landingEvidence"]=CaptureBenchmarkLandingEvidence(),["lastAppliedImpactDamage"]=LastAppliedImpactDamage,["lastLandingSpeed"]=LastLandingSpeed,["lastImpactObject"]=LastImpactObject,["collisionImpulse"]=V(DiagnosticCollisionImpulse),["collisionCollider"]=DiagnosticCollider,["collisionContacts"]=JArray.FromObject(DiagnosticContactEvents),["input"]=Input?new JObject{["steer"]=Input.Steer,["throttle"]=Input.Throttle,["brake"]=Input.Brake,["handbrake"]=Input.Handbrake}:null};
            BenchmarkDamageFiniteJson(snapshot);return snapshot;
        }
        static void BenchmarkDamageFiniteJson(JToken value){if(value is JValue number&&number.Type==JTokenType.Float){double n=(double)number;if(double.IsNaN(n)||double.IsInfinity(n))throw new InvalidOperationException("Nonfinite preserved actual channel");}else if(value is JContainer container)foreach(var child in container.Children())BenchmarkDamageFiniteJson(child);}
        JArray CaptureBenchmarkLandingEvidence()
        {
            var result=new JArray();foreach(var evidence in PhysicalTyreLanding)result.Add(CaptureBenchmarkLandingEvidence(evidence));return result;
        }
        static JObject CaptureBenchmarkLandingEvidence(TyreLandingEvidence evidence)
        {
            var result=new JObject();
            foreach(var field in typeof(TyreLandingEvidence).GetFields(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance))
            {
                object value=field.GetValue(evidence);
                // Only stored x/y/z are evidence; computed normalized properties
                // would recursively manufacture data and fail serialization.
                if(value is Vector3 vector)result[field.Name]=new JObject{["x"]=vector.x,["y"]=vector.y,["z"]=vector.z};
                else result[field.Name]=value==null?JValue.CreateNull():JToken.FromObject(value);
            }
            return result;
        }
        static bool BenchmarkDamageFinite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        internal void RepairBenchmarkDamageOnly()
        {
            physicalState.Validate(false);
            Damage=0;foreach(var t in physicalState.tyres){t.punctured=false;t.gasFraction=1;}
            if(Visual)Visual.Repair();
            // No Repair()/RepairPhysicalState()/ApplyPhysicalState(), no rotor,
            // input, config, body or landing-history reset and no tyre cooling/wear reset.
        }
    }
}
