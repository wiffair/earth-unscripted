using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Isolated actual production fixture regression. Run never closes the Editor.
    // This does not substitute for native elapsed input/camera/physical acceptance.
    public static class BetaSingleSeatSteeringProofVerification
    {
        public static void Run()
        {
            if(Application.isPlaying||UnityEngine.Object.FindAnyObjectByType<GameSession>())
                throw new InvalidOperationException("Single-seat proof regression requires an isolated nonplaying Editor");
            string output=Path.Combine(Path.GetTempPath(),"EarthUnscriptedSingleSeatSteering-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);var samples=new JArray();GameObject root=null;string failure=null;
            try
            {
                root=new GameObject("Owned single-seat production steering fixture");
                var visual=root.AddComponent<CarVisual>();visual.Build(Color.cyan,true,3);
                var candidate=root.GetComponentsInChildren<SingleSeatCandidate>(true).Single();
                var members=Members(visual);
                // Each actual resource contributes three same-named wheel parts; all LODs plus the
                // production instrument root must participate, including inactive LODs.
                int wheelCount=0;
                for(int lod=0;lod<3;lod++)
                {
                    var asset=Resources.Load<TextAsset>("Vehicles/single-seat-lod"+lod);
                    Require(asset,"Actual production LOD resource exists");
                    var pack=JsonUtility.FromJson<SingleSeatCandidate.Pack>(asset.text);
                    int count=pack.parts.Count(p=>p.name=="Steering wheel");Require(count==3,"Three authored steering wheel parts in LOD"+lod);wheelCount+=count;
                }
                Require(members.Length==wheelCount+1&&members.Count(t=>t.name=="Steering wheel")==wheelCount,
                    "Every actual LOD wheel plus instrument member is bound");
                var paths=members.Select(t=>PathFor(root.transform,t)).ToArray();
                Require(paths.Distinct().Count()==members.Length,"Duplicate names have unique deterministic sibling paths");
                var update=typeof(CarVisual).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic);
                Require(update!=null,"Ordinary CarVisual.Update exists");
                visual.SetSteering(0);update.Invoke(visual,null);
                var rest=members.Select(t=>t.localRotation).ToArray();var positions=members.Select(t=>t.localPosition).ToArray();
                var scales=members.Select(t=>t.localScale).ToArray();var axes=members.Select(t=>root.transform.InverseTransformDirection(t.forward)).ToArray();
                foreach(float input in new[]{0f,.17f,0f,-.17f,0f})
                {
                    visual.SetSteering(input);update.Invoke(visual,null);var observed=new JArray();
                    for(int i=0;i<members.Length;i++)
                    {
                        var t=members[i];var expected=Quaternion.AngleAxis(-input*450*.3f,Vector3.forward);
                        Require(Quaternion.Angle(t.localRotation,expected)<.02f,"All actual members follow production mapping: "+paths[i]);
                        Require(Vector3.Distance(t.localPosition,positions[i])<.0001f&&Vector3.Distance(t.localScale,scales[i])<.0001f,"Member position/scale preserved: "+paths[i]);
                        Require(Vector3.Dot(axes[i].normalized,root.transform.InverseTransformDirection(t.forward).normalized)>.999999f,"Member rake preserved: "+paths[i]);
                        if(input==0)Require(Quaternion.Angle(t.localRotation,rest[i])<.02f,"Member returns to observed rest: "+paths[i]);
                        else Require(((Quaternion.Inverse(rest[i])*t.localRotation)*Vector3.up).x*input>0,"Member spin direction: "+paths[i]);
                        observed.Add(new JObject{["path"]=paths[i],["localRotation"]=Q(t.localRotation),["expectedRotation"]=Q(expected)});
                    }
                    samples.Add(new JObject{["input"]=input,["members"]=observed});
                }
                // Ensure an incomplete producer observation cannot silently pass.
                var field=typeof(SingleSeatCandidate).GetField("steering",BindingFlags.Instance|BindingFlags.NonPublic);
                var actual=(System.Collections.Generic.List<Transform>)field.GetValue(candidate);var omitted=actual[0];actual.RemoveAt(0);
                bool refused=false;try{Members(visual);}catch(InvalidOperationException){refused=true;}
                finally{actual.Insert(0,omitted);}
                Require(refused,"Adapter rejects omitted authoritative wheel rather than skipping it");
                actual.Add(omitted);refused=false;
                try{Members(visual);}catch(InvalidOperationException){refused=true;}
                finally{actual.RemoveAt(actual.Count-1);}
                Require(refused,"Adapter rejects duplicate authoritative transform references");
            }
            catch(Exception e){failure=e.ToString();}
            finally
            {
                if(root)UnityEngine.Object.DestroyImmediate(root);
                File.WriteAllText(Path.Combine(output,"result.json"),new JObject{["passed"]=failure==null,["failure"]=failure,["samples"]=samples,
                    ["scope"]="Editor actual CarVisual.Build/SetSteering/Update model3 members and strict binding regression; no native elapsed or unknown-mesh horizontal claim"}.ToString());
            }
            Debug.Log("Single-seat steering proof regression "+(failure==null?"PASS":"FAIL")+" "+output);
            if(failure!=null)throw new InvalidOperationException(failure);
        }
        // Editor compiles into Assembly-CSharp-Editor; keep runtime QA helpers internal.
        static Transform[] Members(CarVisual visual)
        {
            try{return (Transform[])typeof(BetaSteeringAlignmentVerification).GetMethod("ProductionSteeringMembers",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{visual});}
            catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){throw (InvalidOperationException)e.InnerException;}
        }
        static string PathFor(Transform root,Transform member)=>(string)typeof(BetaSteeringAlignmentVerification)
            .GetMethod("MemberPath",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{root,member});
        static JArray Q(Quaternion q)=>new JArray(q.x,q.y,q.z,q.w);
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    }
}
