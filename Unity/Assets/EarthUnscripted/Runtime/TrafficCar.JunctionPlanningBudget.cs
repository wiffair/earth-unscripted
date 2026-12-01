using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        // All actors share one main-thread budget. A work item validates one
        // unchanged legacy curve sample, including all fifteen physical rays.
        // A single physical query is indivisible; it may exceed the soft budget.
        const double JunctionPlanningMilliseconds=2;
        const int MaximumQueuedJunctionPlans=512;
        static readonly Queue<JunctionPlanWork> junctionPlanQueue=new Queue<JunctionPlanWork>();
        static int junctionPlanFrame=-1;
        JunctionPlanWork pendingJunctionPlan;
        internal static int PendingJunctionPlans=>junctionPlanQueue.Count;
        internal static double MaximumJunctionPlanningSliceMilliseconds {get;private set;}
        internal static long JunctionPlanningSteps {get;private set;}
        internal static long JunctionPlanningStarted {get;private set;}
        internal static long JunctionPlanningCompleted {get;private set;}
        internal static long JunctionPlanningRejected {get;private set;}
        internal static long JunctionPlanningCancelled {get;private set;}
        void LateUpdate(){PumpJunctionPlanning(false);ObserveKBSampledStoppedCapture();}
        static void PumpJunctionPlanning(bool verification)
        {
            if(!verification&&junctionPlanFrame==Time.frameCount)return;
            if(verification&&Application.isPlaying)throw new InvalidOperationException("Edit-mode planner verification only");
            junctionPlanFrame=Time.frameCount;
            var timer=Stopwatch.StartNew();
            using var diagnostic=WorkTelemetry.Measure("traffic.plan-budget",null,4);
            while(junctionPlanQueue.Count>0&&timer.Elapsed.TotalMilliseconds<JunctionPlanningMilliseconds)
            {
                var work=junctionPlanQueue.Dequeue();
                if(!work.Alive){work.Dispose();continue;}
                bool more=false;
                try{more=work.Step();JunctionPlanningSteps++;}
                catch(Exception error){work.Fail();UnityEngine.Debug.LogWarning("Traffic junction planning stopped: "+error.Message);}
                if(more&&work.Alive)junctionPlanQueue.Enqueue(work);else work.Dispose();
            }
            MaximumJunctionPlanningSliceMilliseconds=Math.Max(MaximumJunctionPlanningSliceMilliseconds,timer.Elapsed.TotalMilliseconds);
        }
        internal static void PumpJunctionPlanningForVerification()=>PumpJunctionPlanning(true);
        // A deterministic single-work-step hook exercises the SAME queue and
        // state machine without relying on Unity's frozen edit-mode frame clock.
        internal static void StepJunctionPlanningForVerification()
        {
            if(Application.isPlaying)throw new InvalidOperationException("Edit-mode planner verification only");
            if(junctionPlanQueue.Count==0)return;
            var work=junctionPlanQueue.Dequeue();bool more=work.Alive&&work.Step();
            if(more&&work.Alive)junctionPlanQueue.Enqueue(work);else work.Dispose();
        }
        void BeginBudgetedJunctionPlan()
        {
            if(pendingJunctionPlan!=null||junctionPlanQueue.Count>=MaximumQueuedJunctionPlans)return;
            var work=new JunctionPlanWork(this);pendingJunctionPlan=work;junctionPlanQueue.Enqueue(work);JunctionPlanningStarted++;
        }
        void CancelBudgetedJunctionPlan()
        {
            var work=pendingJunctionPlan;pendingJunctionPlan=null;
            if(work==null)return;
            if(!work.Finished)JunctionPlanningCancelled++;
            work.Dispose();
            // Retire the actual queued item immediately, including on scene exit.
            int count=junctionPlanQueue.Count;
            for(int i=0;i<count;i++){var item=junctionPlanQueue.Dequeue();if(!ReferenceEquals(item,work))junctionPlanQueue.Enqueue(item);}
        }
        sealed class JunctionPlanWork:IDisposable
        {
            TrafficCar owner;
            readonly GeoRegion region;
            readonly GeoRoad[] publication;
            readonly GeoRoad road,transition,source;
            readonly int direction;
            readonly Vector3 start;
            readonly Quaternion facing;
            readonly float endProgress;
            readonly CarVisual visual;readonly int damageRevision;
            readonly Vector3[] points=new Vector3[129];
            readonly Quaternion[] rotations=new Quaternion[129];
            readonly float[] arcs=new float[129];
            IEnumerator routine;
            public JunctionPlanWork(TrafficCar car)
            {
                owner=car;region=car.Route.Region;publication=region.roads;road=car.networkRoad;transition=car.junctionTransitionRoad;
                source=car.junctionPhysicalSource;direction=car.Direction;start=car.body.position;facing=car.body.rotation;
                endProgress=car.junctionTransitionEnd;visual=car.Visual;damageRevision=visual?visual.DamageRevision:0;car.KBBeginPlanWork();routine=Run();
            }
            public bool Alive=>owner&&owner.isActiveAndEnabled&&ReferenceEquals(owner.pendingJunctionPlan,this);
            bool Current=>Alive&&ReferenceEquals(owner.Route?.Region,region)&&ReferenceEquals(region.roads,publication)&&
                ReferenceEquals(owner.networkRoad,road)&&ReferenceEquals(owner.junctionTransitionRoad,transition)&&
                ReferenceEquals(owner.junctionPhysicalSource,source)&&owner.Direction==direction&&
                ReferenceEquals(owner.Visual,visual)&&(!visual||visual.DamageRevision==damageRevision)&&owner.junctionTransitionEnd==endProgress&&owner.junctionTransitionNeedsPlan&&!owner.junctionPublicationBlocked&&
                !owner.collisionDynamics&&!owner.Police&&!owner.ManagedPolice&&owner.body.position==start&&Quaternion.Angle(owner.body.rotation,facing)<.001f;
            public int StepCount {get;private set;}
            public bool Finished {get;private set;}
            public bool Step()
            {
                if(!Current){Dispose();return false;}
                StepCount++;return routine.MoveNext();
            }
            void Reject()
            {if(Alive){owner.junctionTransitionCount=0;owner.junctionTransitionArc=0;owner.junctionTransitionRetry=1;Finished=true;JunctionPlanningRejected++;}}
            public void Fail(){Reject();Dispose();}
            public void Dispose()
            {
                var previous=owner;
                if(previous&&ReferenceEquals(previous.pendingJunctionPlan,this)&&!Finished)JunctionPlanningCancelled++;
                owner=null;
                (routine as IDisposable)?.Dispose();routine=null;
                if(previous&&ReferenceEquals(previous.pendingJunctionPlan,this))previous.pendingJunctionPlan=null;
            }
            IEnumerator Run()
            {
                if(!owner.JunctionLanePose(endProgress,out var end,out var endForward,out _)){Reject();yield break;}
                owner.junctionTransitionTargetAnchor=end;
                var startForward=facing*Vector3.forward;
                float chord=Vector3.Distance(start,end);
                if(chord<.01f||chord>20){Reject();yield break;}
                float handle=Mathf.Min(4,chord*.4f);
                var delta=end-start;float cross=startForward.x*endForward.z-startForward.z*endForward.x;
                float startReach=chord,endReach=chord;
                if(Mathf.Abs(cross)>.05f)
                {
                    float incoming=(delta.x*endForward.z-delta.z*endForward.x)/cross;
                    float outgoing=(startForward.x*delta.z-startForward.z*delta.x)/cross;
                    if(incoming>.1f&&outgoing>.1f&&incoming<=12&&outgoing<=12){startReach=incoming;endReach=outgoing;}
                }
                // Same initial curve and five alternatives, same ordering and
                // arithmetic as the retained synchronous production oracle.
                for(int candidate=-1;candidate<5;candidate++)
                {
                    if(!Current)yield break;
                    float incoming=candidate==1?.8f:candidate==2||candidate==4?.55f:1;
                    float outgoing=candidate==1?.8f:candidate==2||candidate==3?.55f:1;
                    float startHandle=candidate<0?handle:Mathf.Min(12,candidate==4?startReach+owner.Metrics.BodyLength*.43f:startReach*incoming);
                    float endHandle=candidate<0?handle:Mathf.Min(12,candidate==4?endReach*.24f:endReach*outgoing);
                    var a=start+startForward*startHandle;var b=end-endForward*endHandle;
                    float polygon=Vector3.Distance(start,a)+Vector3.Distance(a,b)+Vector3.Distance(b,end);
                    int count=Mathf.CeilToInt(polygon/.2f)+1;
                    if(count>points.Length){yield return null;continue;}
                    float arc=0;bool valid=true;
                    for(int i=0;i<count;i++)
                    {
                        if(!Current)yield break;
                        float t=(float)i/(count-1),u=1-t;
                        var p=u*u*u*start+3*u*u*t*a+3*u*t*t*b+t*t*t*end;
                        var tangent=3*u*u*(a-start)+6*u*t*(b-a)+3*t*t*(end-b);
                        if(tangent.sqrMagnitude<.000001f){valid=false;yield return null;break;}
                        if(owner.JunctionPavingPointHeight(p,out float pavingHeight))
                        {
                            p.y=pavingHeight+owner.Rest(Vector3.zero).y;
                            var horizontal=Vector3.ProjectOnPlane(tangent,Vector3.up);float length=horizontal.magnitude;
                            if(length>.0001f)
                            {
                                var step=horizontal/length*.05f;
                                if(owner.JunctionPavingPointHeight(p-step,out float before)&&owner.JunctionPavingPointHeight(p+step,out float after))tangent.y=(after-before)*length/.1f;
                            }
                        }
                        var rotation=Quaternion.LookRotation(tangent,Vector3.up);
                        owner.KBBeginPlanPose(candidate,i,p,rotation);
                        bool supported=owner.JunctionPoseSupported(p,rotation);
                        owner.KBPlanPoseComplete(supported);
                        if(!supported){valid=false;yield return null;break;}
                        if(i>0)arc+=Vector3.Distance(points[i-1],p);
                        points[i]=p;rotations[i]=rotation;arcs[i]=arc;
                        yield return null;
                    }
                    if(!valid)continue;
                    if(!Current)yield break;
                    // Only a complete candidate is published. Every later
                    // movement still runs its original support/body sweeps.
                    Array.Copy(points,owner.junctionTransitionPoints,count);Array.Copy(rotations,owner.junctionTransitionRotations,count);Array.Copy(arcs,owner.junctionTransitionArcs,count);
                    owner.junctionTransitionCount=count;owner.junctionTransitionArc=0;owner.junctionTransitionNeedsPlan=false;owner.KBPlanAccepted();Finished=true;JunctionPlanningCompleted++;
                    yield break;
                }
                Reject();
            }
        }
    }
}
