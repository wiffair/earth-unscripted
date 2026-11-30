using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Scalar context/availability contracts against the actual observer hooks.
    // No physical support query, simulation, replay, private writer or native
    // world is invoked. Forced diagnostic admission applies only to this actor.
    public static class KFObserverFreshnessContracts
    {
        const BindingFlags I=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static int checks;
        static void Need(bool yes,string reason){checks++;if(!yes)throw new InvalidDataException(reason);}
        static FieldInfo Field(object instance,string name)
        {return instance.GetType().GetField(name,I)??throw new MissingFieldException(instance.GetType().Name,name);}
        static object Get(object instance,string name)=>Field(instance,name).GetValue(instance);
        static void Set(object instance,string name,object value)=>Field(instance,name).SetValue(instance,value);
        static object Call(TrafficCar car,string name,params object[] args)
        {return (typeof(TrafficCar).GetMethod(name,I)??throw new MissingMethodException(name)).Invoke(car,args);}
        static bool Current(TrafficCar car)=>(bool)Call(car,"KBHasCurrentSupportFailure");
        static Array Failures(TrafficCar car)=>(Array)Get(car,"kbCandidateFailures");
        static void FailureField(TrafficCar car,string name,object value)
        {
            var array=Failures(car);bool found=false;
            for(int i=0;i<array.Length;i++)
            {
                object item=array.GetValue(i);if(!(bool)Get(item,"available"))continue;
                Set(item,name,value);array.SetValue(item,i);found=true;
            }
            Need(found,"Fixture requires an actual recorded available failure for "+name);
        }
        static void Fresh(TrafficCar car)=>FailureField(car,"wallTime",Time.realtimeSinceStartupAsDouble);
        static void Negative(TrafficCar car,string name,Action apply,Action restore)
        {
            Fresh(car);Need(Current(car),name+": baseline current before isolated mutation");
            try{apply();Need(!Current(car),name+": changed context rejected");}
            finally{restore();}
            Fresh(car);Need(Current(car),name+": restored context current");
        }
        static GeoRoad Road(string id)=>new GeoRoad{id=id,points=new[]{Vector3.zero,Vector3.forward*20},length=20,width=7};
        static GeoRegion Region(GeoRoad[] roads)=>new GeoRegion{circuit=true,roads=roads,route=new[]{Vector3.zero,Vector3.forward*20}};
        static void Record(TrafficCar car,Rigidbody body,int candidate=0)
        {
            Call(car,"KBBeginPlanPose",candidate,4,body.position,body.rotation);
            Call(car,"KBSupportCell",2,1);
            Call(car,"KBSupportBegin",body.position-Vector3.up,body.position.y-1,false);
            Call(car,"KBRecordSupportFailure","KF scalar refusal contract only");
            Call(car,"KBPlanPoseComplete",false);
        }
        static int Available(TrafficCar car)=>((JArray)Call(car,"CaptureKBSupportFailures")).Count;
        static void ActualFreshnessAndRetirement()
        {
            GameObject root=null,other=null;
            try
            {
                root=new GameObject("KF scalar observer context fixture only");
                var body=root.AddComponent<Rigidbody>();var box=root.AddComponent<BoxCollider>();
                box.center=new Vector3(0,.85f,0);box.size=new Vector3(2,.9f,4.25f);VehicleGeometry.ApplyCollider(box,0);
                var car=root.AddComponent<TrafficCar>();Call(car,"Awake");
                car.Visual=root.AddComponent<CarVisual>();other=new GameObject("KF alternate visual reference only");var otherVisual=other.AddComponent<CarVisual>();
                var visual=car.Visual;var source=Road("source");var target=Road("target");var roads=new[]{source,target};var region=Region(roads);var route=new RoutePath(region);car.Route=route;
                body.position=new Vector3(7,20,9);body.rotation=Quaternion.identity;
                Set(car,"networkRoad",target);Set(car,"junctionPhysicalSource",source);Set(car,"junctionTransitionRoad",target);Set(car,"junctionTransitionPublication",roads);
                Set(car,"junctionTransitionNeedsPlan",true);Set(car,"junctionTransitionCount",0);Set(car,"junctionPublicationBlocked",false);Set(car,"junctionTransitionEnd",6f);Set(car,"junctionObservationGate","owned-asphalt-support");car.Direction=1;
                var type=typeof(TrafficCar).GetNestedType("KBSupportFailure",BindingFlags.NonPublic)??throw new MissingMemberException("KBSupportFailure");
                Set(car,"kbSupportAdmitted",true);Set(car,"kbCandidateFailures",Array.CreateInstance(type,6));
                Call(car,"KBBeginPlanWork");Record(car,body);Need(Current(car),"Same publication, physical context and fresh actual failure admitted");
                Negative(car,"roads publication identity",()=>region.roads=(GeoRoad[])roads.Clone(),()=>region.roads=roads);
                Negative(car,"transition publication identity",()=>Set(car,"junctionTransitionPublication",(GeoRoad[])roads.Clone()),()=>Set(car,"junctionTransitionPublication",roads));
                Negative(car,"region identity",()=>car.Route=new RoutePath(Region(roads)),()=>car.Route=route);
                Negative(car,"source identity with same id",()=>Set(car,"junctionPhysicalSource",Road("source")),()=>Set(car,"junctionPhysicalSource",source));
                Negative(car,"target identity with same id",()=>Set(car,"networkRoad",Road("target")),()=>Set(car,"networkRoad",target));
                Negative(car,"transition road identity with same id",()=>Set(car,"junctionTransitionRoad",Road("target")),()=>Set(car,"junctionTransitionRoad",target));
                var anchor=body.position;var rotation=body.rotation;
                Negative(car,"body translation",()=>body.position=anchor+Vector3.right*.01f,()=>body.position=anchor);
                Negative(car,"body quaternion",()=>body.rotation=Quaternion.Euler(.1f,.1f,.1f),()=>body.rotation=rotation);
                Negative(car,"missing body",()=>Set(car,"body",null),()=>Set(car,"body",body));
                Negative(car,"visual reference",()=>car.Visual=otherVisual,()=>car.Visual=visual);
                int model=visual.Model,damage=visual.DamageRevision;
                // Backing fields mutate only scalar test context; no appearance
                // factory/mesh write or changed physical model is simulated.
                Negative(car,"same visual different model",()=>Set(visual,"<Model>k__BackingField",model+1),()=>Set(visual,"<Model>k__BackingField",model));
                Negative(car,"same visual damage revision",()=>Set(visual,"<DamageRevision>k__BackingField",damage+1),()=>Set(visual,"<DamageRevision>k__BackingField",damage));
                Negative(car,"direction",()=>car.Direction=-1,()=>car.Direction=1);
                Negative(car,"transition end",()=>Set(car,"junctionTransitionEnd",6.1f),()=>Set(car,"junctionTransitionEnd",6f));
                Negative(car,"not awaiting plan",()=>Set(car,"junctionTransitionNeedsPlan",false),()=>Set(car,"junctionTransitionNeedsPlan",true));
                Negative(car,"connector already present",()=>Set(car,"junctionTransitionCount",1),()=>Set(car,"junctionTransitionCount",0));
                Negative(car,"publication blocked",()=>Set(car,"junctionPublicationBlocked",true),()=>Set(car,"junctionPublicationBlocked",false));
                Negative(car,"plan accepted flag",()=>Set(car,"kbPlanAccepted",true),()=>Set(car,"kbPlanAccepted",false));
                Negative(car,"diagnostic admission off",()=>Set(car,"kbSupportAdmitted",false),()=>Set(car,"kbSupportAdmitted",true));
                var failures=Failures(car);
                Negative(car,"failure array absent",()=>Set(car,"kbCandidateFailures",null),()=>Set(car,"kbCandidateFailures",failures));
                long plan=(long)Get(car,"kbPlanSequence");
                Negative(car,"failure belongs to another plan",()=>FailureField(car,"plan",plan-1),()=>FailureField(car,"plan",plan));
                Fresh(car);FailureField(car,"wallTime",Time.realtimeSinceStartupAsDouble-3);Need(!Current(car),"Failure older than2.5s rejected");
                Fresh(car);Need(Current(car),"Fresh wall clock accepted after expiry case");
                FailureField(car,"wallTime",Time.realtimeSinceStartupAsDouble+60);Need(!Current(car),"Future timestamp/clock reversal rejected");
                Fresh(car);Need(Current(car),"Fresh wall clock accepted after reverse-clock case");
                // The context output must retain the value at plan begin even
                // if the current visual object changes model afterwards.
                Set(visual,"<Model>k__BackingField",model+1);
                try{var snapshot=(JObject)Call(car,"CaptureKBStoppedActor");Need((int)snapshot["supportWitnessContext"]["modelAtPlanBegin"]==model,"Reported model at plan begin is frozen");Need(!(bool)snapshot["supportWitnessContext"]["hasCurrentSupportFailure"],"Captured context marks changed model stale");}
                finally{Set(visual,"<Model>k__BackingField",model);}
                Fresh(car);
                Call(car,"KBBeginPlanPose",1,0,body.position,body.rotation);Call(car,"KBPlanPoseComplete",true);
                Need(Available(car)==1,"Successful different candidate adds no failure or inherited probe");
                Call(car,"KBPlanAccepted");Need(Available(car)==0&&!Current(car),"Actual accepted plan clears all availability and current gate");
                Need(!(bool)Call(car,"KBRecordSupportFailure","after accepted"),"Inactive accepted pose cannot record a failure");Need(Available(car)==0,"Accepted pose cannot revive retired failure");
                Call(car,"KBBeginPlanWork");Record(car,body);Need(Current(car),"Fresh later plan can acquire a new actual failure");
                long before=(long)Get(car,"kbPlanSequence");Call(car,"KBBeginPlanWork");Need((long)Get(car,"kbPlanSequence")==before+1&&Available(car)==0&&!Current(car),"Actual new-plan hook advances sequence and clears prior availability");
                Set(car,"junctionObservationGate","plan-pending");Call(car,"KBBeginPlanPose",0,0,body.position,body.rotation);Call(car,"KBPlanPoseComplete",false);
                Need(Available(car)==1&&!Current(car),"Skipped support stage cannot inherit a previous point/overlap/body-clearance witness");
                var skipped=((JArray)Call(car,"CaptureKBSupportFailures"))[0];Need(skipped["point"].Type==JTokenType.Null&&skipped["bodyOverlap"].Type==JTokenType.Null,"New candidate working state clears prior point and overlap availability");
                Call(car,"KBBeginPlanWork");Call(car,"KBBeginPlanPose",0,0,body.position,body.rotation);Call(car,"KBPlanPoseComplete",true);Need(Available(car)==0&&!Current(car),"Successful first pose cannot fabricate a failure");
                Need(body.position==anchor&&body.rotation==rotation,"Fixture restores real body pose without driving/simulation");
            }
            finally{if(other)UnityEngine.Object.DestroyImmediate(other);if(root)UnityEngine.Object.DestroyImmediate(root);}
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-earthCandidateReport");if(index<0||index+1>=args.Length)throw new ArgumentException("-earthCandidateReport required");string output=args[index+1];
            var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;Exception failure=null;checks=0;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");GameSession.SuppressAutomaticLaunch=true;ActualFreshnessAndRetirement();}
            catch(Exception error){failure=error;}
            finally{GameSession.SuppressAutomaticLaunch=suppressed;Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppressed;
            var report=new JObject{["status"]=failure==null&&restored?"passed":"failed",["checks"]=checks,["error"]=failure?.ToString(),["globalsRestoredBeforeExit"]=restored,["scope"]="Actual observer freshness/context gate, model-at-plan snapshot and success/new-plan/probe availability only. Controlled scalar Editor fixtures; no native world, physical support query/replay, failed-ray reproduction or performance acceptance."};
            File.WriteAllText(output,report.ToString());if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&restored?0:1);
        }
    }
}
