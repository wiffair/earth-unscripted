using System;
using UnityEngine;
using UnityEngine.InputSystem;
namespace EarthUnscripted
{
    // Explicit opt-in integration API, no automatic installation/UI trigger. Carries the same immutable seed.
    [DefaultExecutionOrder(-50)]
    public sealed class StigRoadAssist : MonoBehaviour
    {
        public struct LaneObservation {public bool Ready;public Vector3 Aim,LanePoint;public float PreviewTarget,Curvature;public StigTrafficLanePreview TrafficPreview;}
        GameSession session;RoutePath guide;Func<float,float,LaneObservation> observe;StigRoadDriverV2 driver;bool priorInput;
        public StigTrafficRouteBinding TrafficRoute {get;private set;}
        public bool Driving{get;private set;}public string StopReason{get;private set;}
        public void Begin(GameSession owner,RoutePath route,Func<float,float,LaneObservation> admittedLaneObserver,byte[] retainedSeed,string seedSha256)
        {
            if(Driving||!owner||!owner.BootReady||owner.Menu||owner.Network.Active||owner.World.IsCircuit||owner.Run.Active||route==null||route.IsClosed||admittedLaneObserver==null||owner.Car.NetworkDriven||!owner.Input.enabled)throw new InvalidOperationException("Explicit ordinary stopped free-road session and admitted open-route observer required");
            if(owner.Car.AbsoluteSpeed>1)throw new InvalidOperationException("Stop before handing ordinary input to Stig");
            owner.Car.UseAutomaticTransmissionForDriver();
            var control=new StigRoadDriverV2(owner,retainedSeed,seedSha256);session=owner;guide=route;TrafficRoute=new StigTrafficRouteBinding(owner,route,this);observe=admittedLaneObserver;driver=control;priorInput=owner.Input.enabled;owner.Input.enabled=false;Driving=true;StopReason=null;
        }
        void Update()
        {
            if(!Driving)return;
            var k=Keyboard.current;
            var pad=Gamepad.current;bool padOverride=pad!=null&&(pad.leftStick.ReadValue().sqrMagnitude>.04f||pad.rightStick.ReadValue().sqrMagnitude>.04f||pad.leftTrigger.ReadValue()>.15f||pad.rightTrigger.ReadValue()>.15f||pad.startButton.wasPressedThisFrame||pad.buttonSouth.wasPressedThisFrame);
            if(session.Menu||!session.BootReady||session.Network.Active||padOverride||k!=null&&(k.escapeKey.wasPressedThisFrame||k.wKey.wasPressedThisFrame||k.sKey.wasPressedThisFrame||k.aKey.wasPressedThisFrame||k.dKey.wasPressedThisFrame||k.spaceKey.wasPressedThisFrame))Cancel("Human input or session change");
        }
        void FixedUpdate()
        {
            if(!Driving||Time.timeScale==0)return;
            try
            {
                var c=session.Car;float station=guide.Closest(c.Body.position,out _,out _),look=Mathf.Max(12,c.AbsoluteSpeed*.8f+6);var lane=observe(station,look);
                if(station>=guide.Length-20){Cancel("Recorded open route completed");return;}
                Vector3 forward=guide.PlanarForward(station),right=Vector3.Cross(Vector3.up,forward),velocity=Vector3.ProjectOnPlane(c.Body.linearVelocity,Vector3.up);
                float heading=Vector3.SignedAngle(c.transform.forward,forward,Vector3.up)*Mathf.Deg2Rad,line=Vector3.Dot(c.Body.position-lane.LanePoint,right),side=velocity.sqrMagnitude>1?Vector3.SignedAngle(c.transform.forward,velocity,Vector3.up)*Mathf.Deg2Rad:0;
                driver.Step(session,lane.Aim,lane.PreviewTarget,lane.Ready,heading,line,lane.Curvature,side,Time.fixedDeltaTime,0,lane.TrafficPreview,TrafficRoute);
            }
            catch(Exception error){Cancel("Stig road control refused: "+error.Message);Debug.LogWarning(StopReason);}
        }
        public void Cancel(string reason)
        {
            if(!Driving)return;Driving=false;StopReason=reason;if(session&&session.Input){session.Input.Throttle=session.Input.Brake=session.Input.Handbrake=session.Input.Steer=0;session.Input.enabled=priorInput;}
        }
        void OnDisable(){Cancel("Road Stig disabled");}
        void OnDestroy(){Cancel("Road Stig removed");}
    }
}
