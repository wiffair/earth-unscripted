using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class JC9TrafficPlanningContracts
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly Type fixture=typeof(TrafficJunctionTransitionVerification);
        static readonly Type world=fixture.GetNestedType("World",BindingFlags.NonPublic);
        static int checks,successes,failures;
        static void Need(bool ok,string why){checks++;if(!ok)throw new InvalidDataException("JC9 budgeted traffic: "+why);}
        static object Get(TrafficCar car,string name)=>typeof(TrafficCar).GetField(name,Hidden).GetValue(car);
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static object Call(TrafficCar car,string name)=>typeof(TrafficCar).GetMethod(name,Hidden).Invoke(car,null);
        static T Field<T>(object value,string name)=>(T)world.GetField(name).GetValue(value);
        static object Create(float turn,bool support=true,float shift=0)
        {
            var roads=(GeoRoad[])fixture.GetMethod("Pair",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{turn,6.8f,6.8f});
            foreach(var road in roads)for(int i=0;i<road.points.Length;i++)road.points[i]+=Vector3.right*shift;
            return Activator.CreateInstance(world,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{-1,roads[0],roads[1],support},null);
        }
        static void Reach(object value)=>world.GetMethod("ReachConnector").Invoke(value,null);
        static void Drain(TrafficCar car,Rigidbody body)
        {
            var point=body.position;var rotation=body.rotation;int steps=0;
            while(Get(car,"pendingJunctionPlan")!=null&&steps++<10000)
            {
                TrafficCar.StepJunctionPlanningForVerification();
                Need(body.position.Equals(point)&&body.rotation.Equals(rotation),"planning never writes the actual rigidbody pose");
                if(Get(car,"pendingJunctionPlan")!=null)Need((int)Get(car,"junctionTransitionCount")==0,"no partial curve is published");
            }
            Need(steps<10000&&Get(car,"pendingJunctionPlan")==null,"bounded original six-candidate search completes");
        }
        static void Compare(float turn)
        {
            using(var value=(IDisposable)Create(turn))
            {
                var car=Field<TrafficCar>(value,"car");var body=Field<Rigidbody>(value,"body");Reach(value);
                bool expected=(bool)Call(car,"PlanJunctionTransition");int count=(int)Get(car,"junctionTransitionCount");
                var points=(Vector3[])((Vector3[])Get(car,"junctionTransitionPoints")).Clone();var rotations=(Quaternion[])((Quaternion[])Get(car,"junctionTransitionRotations")).Clone();var arcs=(float[])((float[])Get(car,"junctionTransitionArcs")).Clone();
                Set(car,"junctionTransitionNeedsPlan",true);Set(car,"junctionTransitionCount",0);Set(car,"junctionTransitionArc",0f);Set(car,"junctionTransitionRetry",0f);
                Call(car,"BeginBudgetedJunctionPlan");Drain(car,body);
                bool actual=!(bool)Get(car,"junctionTransitionNeedsPlan");Need(actual==expected,"actual production synchronous and incremental planners agree for turn "+turn);Need((int)Get(car,"junctionTransitionCount")==count,"published curve count equals original");
                if(expected)
                {
                    successes++;var got=(Vector3[])Get(car,"junctionTransitionPoints");var facing=(Quaternion[])Get(car,"junctionTransitionRotations");var distance=(float[])Get(car,"junctionTransitionArcs");
                    for(int i=0;i<count;i++)Need(got[i].Equals(points[i])&&facing[i].Equals(rotations[i])&&distance[i].Equals(arcs[i]),"every accepted source sample/rotation/arc exactly equals the original physical planner");
                }
                else failures++;
            }
        }
        static void Invalidated(string kind)
        {
            using(var value=(IDisposable)Create(0))
            {
                var car=Field<TrafficCar>(value,"car");var body=Field<Rigidbody>(value,"body");var region=Field<GeoRegion>(value,"region");Reach(value);
                Call(car,"BeginBudgetedJunctionPlan");TrafficCar.StepJunctionPlanningForVerification();Need(Get(car,"pendingJunctionPlan")!=null,"test changes context during an unfinished actual search");
                if(kind=="publication")region.roads=(GeoRoad[])region.roads.Clone();
                else if(kind=="pose"){body.position+=Vector3.right*.25f;Physics.SyncTransforms();}
                else if(kind=="inactive")car.gameObject.SetActive(false);
                else Call(car,"ResetJunctionTransition");
                var point=body.position;TrafficCar.StepJunctionPlanningForVerification();
                Need(Get(car,"pendingJunctionPlan")==null&&TrafficCar.PendingJunctionPlans==0,"changed "+kind+" retires queued work");Need((int)Get(car,"junctionTransitionCount")==0&&body.position.Equals(point),"changed "+kind+" cannot publish or teleport an old curve");
            }
        }
        static void Unsupported()
        {
            using(var value=(IDisposable)Create(0,false))
            {
                var car=Field<TrafficCar>(value,"car");var body=Field<Rigidbody>(value,"body");var region=Field<GeoRegion>(value,"region");var target=region.roads[1];
                Set(car,"junctionTransitionRoad",target);Set(car,"networkRoad",target);Set(car,"junctionTransitionPublication",region.roads);Set(car,"junctionTransitionEnd",6f);Set(car,"junctionTransitionNeedsPlan",true);
                bool expected=(bool)Call(car,"PlanJunctionTransition");Need(!expected,"original planner refuses missing owned physical asphalt");Set(car,"junctionTransitionCount",0);Set(car,"junctionTransitionNeedsPlan",true);Call(car,"BeginBudgetedJunctionPlan");Drain(car,body);
                Need((bool)Get(car,"junctionTransitionNeedsPlan")&&(int)Get(car,"junctionTransitionCount")==0,"incremental planner also refuses missing support");failures++;
            }
        }
        static int Steps(object work)=>(int)work.GetType().GetProperty("StepCount").GetValue(work);
        static void Fairness()
        {
            using(var one=(IDisposable)Create(0))using(var two=(IDisposable)Create(0,true,250))
            {
                var a=Field<TrafficCar>(one,"car");var b=Field<TrafficCar>(two,"car");Reach(one);Reach(two);Call(a,"BeginBudgetedJunctionPlan");Call(b,"BeginBudgetedJunctionPlan");var first=Get(a,"pendingJunctionPlan");var second=Get(b,"pendingJunctionPlan");
                TrafficCar.StepJunctionPlanningForVerification();Need(Steps(first)==1&&Steps(second)==0,"first actual actor consumes one work item");TrafficCar.StepJunctionPlanningForVerification();Need(Steps(first)==1&&Steps(second)==1,"second actor receives the next work item");TrafficCar.StepJunctionPlanningForVerification();TrafficCar.StepJunctionPlanningForVerification();Need(Steps(first)==2&&Steps(second)==2,"global queue rotates fairly rather than finishing one actor first");Call(a,"ResetJunctionTransition");Call(b,"ResetJunctionTransition");Need(TrafficCar.PendingJunctionPlans==0,"both actual cancellations release queued work");
            }
        }
        public static JObject RunContracts()
        {
            Need(!Application.isPlaying,"bounded actual Unity physics fixtures outside live gameplay");checks=successes=failures=0;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;
            try
            {
                GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;Time.timeScale=1;
                foreach(float turn in new[]{0f,30f,60f,90f,-30f,-60f,-90f})Compare(turn);
                Unsupported();foreach(string kind in new[]{"publication","pose","inactive","reset"})Invalidated(kind);Fairness();Need(successes>0&&failures>0,"both accepted and refused physical searches exercised");Need(TrafficCar.PendingJunctionPlans==0,"no test search remains queued");Need(TrafficCar.JunctionPlanningStarted==TrafficCar.JunctionPlanningCompleted+TrafficCar.JunctionPlanningRejected+TrafficCar.JunctionPlanningCancelled,"every actual queued search has one completion, refusal or cancellation");
                return new JObject{["status"]="passed",["checks"]=checks,["successfulOracles"]=successes,["refusedOracles"]=failures,["scope"]="Actual production emitted pavement/colliders, synchronous planner oracle versus incremental planner with exact accepted curves, missing support, publication/pose/lifetime/reset cancellation, no partial publication/body movement, and global actor fairness. Not a native frame-time or full regression pass."};
            }
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;GameSession.SuppressAutomaticLaunch=suppressed;}
        }
    }
}
