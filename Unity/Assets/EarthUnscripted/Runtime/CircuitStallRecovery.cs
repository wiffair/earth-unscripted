using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Explicit circuit-practice recovery owner. Uses ordinary automatic pedals and
    // the same checked rear clearance/support query as road practice. No pose writes.
    internal sealed class CircuitStallRecovery
    {
        enum Phase{Monitoring,Takeup,StopBeforeReverse,Reversing,StopAfterReverse,AwaitSupportedRecovery}
        Phase phase;
        Vector3 anchor,reverseOrigin,reverseDirection,progressAnchor,retryProgressAnchor;
        bool haveAnchor;
        double began,lastCheck,stoppedAt;
        float withoutProgressSeconds;bool haveProgressAnchor;
        float heldSteer,effort,stalledSeconds;
        public int ReverseAttempts{get;private set;}
        public int SupportedRecoveries{get;private set;}
        public bool Active=>phase!=Phase.Monitoring;
        public bool NeedsSupportedRecovery=>phase==Phase.AwaitSupportedRecovery;
        public bool InvalidatesLap=>phase==Phase.Reversing||phase==Phase.StopAfterReverse||NeedsSupportedRecovery;
        public string Reason{get;private set;}="monitoring";
        public static bool Stalled(float speed,float target,bool streaming,int contacts)=>speed<.6f&&target>2&&!streaming&&contacts>=2;
        public static float TakeupPower(float seconds)=>Mathf.Lerp(.2f,1,Mathf.Clamp01(seconds/2));
        public void RequestSupportedRecovery(string reason){phase=Phase.AwaitSupportedRecovery;Reason=reason;}
        public void ResetAfterSupportedRecovery(Vector3 position){phase=Phase.Monitoring;haveAnchor=false;stalledSeconds=0;withoutProgressSeconds=0;haveProgressAnchor=false;ReverseAttempts=0;SupportedRecoveries++;progressAnchor=position;Reason="supported recovery; retrying approach";}
        public bool Apply(GameSession session,SilverstoneComparisonCommand normal,float delta,double now,out SilverstoneComparisonCommand output)
        {
            var car=session.Car;output=normal;
            if(phase==Phase.Monitoring)
            {
                int contacts=0;foreach(bool contact in car.WheelGrounded)if(contact)contacts++;
                if(!haveAnchor){anchor=car.Body.position;haveAnchor=true;}
                if(!haveProgressAnchor){progressAnchor=retryProgressAnchor=car.Body.position;haveProgressAnchor=true;}
                if(Vector3.ProjectOnPlane(car.Body.position-progressAnchor,Vector3.up).magnitude>4&&car.AbsoluteSpeed>2)
                {withoutProgressSeconds=0;progressAnchor=car.Body.position;}
                else withoutProgressSeconds+=delta;
                if(withoutProgressSeconds>25&&car.AbsoluteSpeed<1.2f&&!car.StreamingBrake)
                {RequestSupportedRecovery("no meaningful progress after25seconds, including limited-wheel support");output.Brake=output.Handbrake=1;return true;}
                if(Vector3.ProjectOnPlane(car.Body.position-retryProgressAnchor,Vector3.up).magnitude>20){ReverseAttempts=0;retryProgressAnchor=car.Body.position;}
                if(!Stalled(car.AbsoluteSpeed,normal.TargetMps,car.StreamingBrake,contacts)||Vector3.ProjectOnPlane(car.Body.position-anchor,Vector3.up).magnitude>.4f){anchor=car.Body.position;stalledSeconds=0;return false;}
                stalledSeconds+=delta;if(stalledSeconds<3)return false;
                phase=Phase.Takeup;began=now;anchor=car.Body.position;heldSteer=normal.Steer;Reason="gently increasing power to move off";
            }
            output=new SilverstoneComparisonCommand{TargetMps=normal.TargetMps,Diagnostic=normal.Diagnostic};
            if(car.StreamingBrake){output.Brake=1;output.Handbrake=1;Reason="waiting for physical coverage";return true;}
            if(phase==Phase.Takeup)
            {
                if(car.AbsoluteSpeed>.8f&&Vector3.ProjectOnPlane(car.Body.position-anchor,Vector3.up).magnitude>.5f){phase=Phase.Monitoring;stalledSeconds=0;haveAnchor=false;Reason="moving again";return false;}
                output.Steer=heldSteer;output.Throttle=TakeupPower((float)(now-began));
                if(now-began<3.5)return true;
                phase=Phase.StopBeforeReverse;began=now;output.Throttle=0;
            }
            if(phase==Phase.StopBeforeReverse)
            {
                output.Brake=output.Handbrake=1;
                if(car.AbsoluteSpeed>.08f&&now-began<3)return true;
                if(ReverseAttempts>=2){RequestSupportedRecovery("two checked reverse retries exhausted");return true;}
                reverseDirection=Vector3.ProjectOnPlane(car.transform.forward,Vector3.up).normalized;
                if(!car.ReverseMovementClear(-reverseDirection,3,out string why)){RequestSupportedRecovery("reverse refused: "+why);return true;}
                ReverseAttempts++;reverseOrigin=car.Body.position;began=now;lastCheck=now;effort=.15f;phase=Phase.Reversing;Reason="checked reverse to retry corner";
                car.UseAutomaticTransmissionForDriver();
            }
            if(phase==Phase.Reversing)
            {
                float backed=Vector3.Dot(reverseOrigin-car.Body.position,reverseDirection);
                bool clear=true;if(now-lastCheck>=.25){lastCheck=now;clear=car.ReverseMovementClear(-reverseDirection,.5f,out _);}
                if(!clear||backed>=2.5f||now-began>=14||Vector3.ProjectOnPlane(car.Body.position-reverseOrigin,Vector3.up).magnitude>3)
                {phase=Phase.StopAfterReverse;began=now;stoppedAt=0;Reason=clear?"reverse complete; stopping to retry":"reverse clearance changed; stopping";}
                else
                {
                    output.Brake=output.Handbrake=0;effort=Mathf.Clamp(effort+Mathf.Clamp((.7f-car.AbsoluteSpeed)*.2f,-.08f,.08f)*delta,.08f,1);
                    if(car.AbsoluteSpeed>.8f)output.Throttle=.5f;else output.Brake=effort;
                    return true;
                }
            }
            if(phase==Phase.StopAfterReverse)
            {
                output.Throttle=.5f;output.Brake=0;output.Handbrake=1;
                if(car.AbsoluteSpeed<.08f){if(stoppedAt==0)stoppedAt=now;if(now-stoppedAt>.4){phase=Phase.Monitoring;haveAnchor=false;stalledSeconds=0;car.UseAutomaticTransmissionForDriver();Reason="retrying forward approach";return false;}}else stoppedAt=0;
                if(now-began>4)RequestSupportedRecovery("reverse did not settle");
                return true;
            }
            output.Throttle=0;output.Brake=output.Handbrake=1;return true;
        }
        public JObject Export()=>new JObject{["phase"]=phase.ToString(),["reason"]=Reason,["reverseAttempts"]=ReverseAttempts,["supportedRecoveries"]=SupportedRecoveries,["stalledSeconds"]=stalledSeconds,["withoutProgressSeconds"]=withoutProgressSeconds,["ordinaryPedalsOnly"]=true};
    }
}
