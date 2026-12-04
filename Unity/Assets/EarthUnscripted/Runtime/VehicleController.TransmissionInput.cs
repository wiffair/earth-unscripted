using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        bool physicalHumanTransmissionOwned,physicalProgrammaticStart;
        int physicalHumanTransmissionMode,physicalHumanRequestedGear;
        string physicalTransmissionRoutingIssue="";
        public bool PhysicalShiftFailed=>physicalMotion.AutomaticShift.Failed;
        public string PhysicalShiftPhase=>physicalMotion.AutomaticShift.Phase.ToString();
        public int PhysicalPendingGear=>physicalMotion.PendingGear;
        public float PhysicalEffectiveClutch=>(float)physicalStep.EffectiveClutchEngagement;
        public bool PhysicalEngineRunning=>!PhysicalModelActive||physicalMotion.EngineRunning;
        public string PhysicalTransmissionStatus
        {
            get
            {
                string mode=PhysicalAutomatic?"Automatic":PhysicalClutchAssistance?"Semi-auto":"Manual";
                string gear=PhysicalGear==0?"N":PhysicalGear<0?"R":PhysicalGear.ToString();
                if(!string.IsNullOrEmpty(physicalTransmissionRoutingIssue))return mode+" · "+physicalTransmissionRoutingIssue;
                if(!PhysicalEngineRunning)return mode+" · engine stopped — press Start with clutch down";
                if(physicalStep.ManualGearRequestRefused)
                {
                    string why=physicalStep.ManualGearRefusalReason.ToString();
                    return mode+" · "+(why=="ClutchEngaged"?"Press the clutch to change gear":why=="Direction"?"Stop before changing direction":why=="OverRev"?"That gear would over-rev the engine":"Gear change refused");
                }
                if(physicalStep.AutomaticShiftFailed)return mode+" · shift assistance stopped; select manual or reset";
                return mode+" · gear "+gear;
            }
        }
        // Explicit stopped-car AI handoff preserves the player's saved mode.
        // Starting a previously stalled engine is an actual finite starter request.
        public void UseAutomaticTransmissionForDriver()
        {
            PhysicalAutomatic=true;PhysicalRequestedGear=null;PhysicalRequestedShiftAssistance=false;PhysicalClutchAssistance=true;
            physicalProgrammaticStart=PhysicalModelActive&&!physicalMotion.EngineRunning;
            PhysicalStartRequested=physicalProgrammaticStart;PhysicalClutchEngagement=physicalProgrammaticStart?0:1;
            physicalHumanTransmissionOwned=false;physicalTransmissionRoutingIssue="";
            pedals.Reset();
        }
        bool RouteHumanTransmissionInput()
        {
            if(!PhysicalModelActive||NetworkDriven||!Input||!Input.enabled||Input.AutodriveControlOwned||Input.Profile==null)
            {
                if(physicalHumanTransmissionOwned)UseAutomaticTransmissionForDriver();
                if(physicalProgrammaticStart)
                {
                    physicalProgrammaticStart=!physicalMotion.EngineRunning;
                    PhysicalStartRequested=physicalProgrammaticStart;PhysicalClutchEngagement=physicalProgrammaticStart?0:1;
                }
                return false; // Native/AI fixtures retain their explicit physical requests.
            }
            int mode=Mathf.Clamp(Input.SelectedTransmissionMode,0,2);
            if(!physicalHumanTransmissionOwned||mode!=physicalHumanTransmissionMode)pedals.Reset();
            physicalHumanTransmissionOwned=true;physicalHumanTransmissionMode=mode;physicalProgrammaticStart=false;
            physicalHumanRequestedGear=Input.SelectedGear;physicalTransmissionRoutingIssue="";
            PhysicalAutomatic=mode==0;PhysicalRequestedShiftAssistance=mode==1;PhysicalClutchAssistance=mode!=2;
            PhysicalStartRequested=Input.StartEngineHeld;
            float pedal=Input.ClutchPedal;
            bool clutchFinite=!float.IsNaN(pedal)&&!float.IsInfinity(pedal);
            // A menu-owned stop operates the clutch as well as the service
            // brake. Leaving a manual clutch engaged would stall the engine
            // immediately before applying the newly selected transmission mode.
            // This is a physical open-clutch request, never a velocity reset.
            PhysicalClutchEngagement=Input.ControlledStop?0:mode==2?(clutchFinite?1-Mathf.Clamp01(pedal):0):PhysicalStartRequested?0:1;
            if(mode==2&&!clutchFinite)physicalTransmissionRoutingIssue="Clutch input unavailable; clutch held open";
            if(mode==0)PhysicalRequestedGear=null;
            else
            {
                int requested=physicalHumanRequestedGear;
                if(requested< -1||requested>physicalConfig.GearCount)
                {
                    physicalTransmissionRoutingIssue="Gear "+requested+" is unavailable in this car";
                    PhysicalRequestedGear=PhysicalGear; // Hold actual gear; never silently substitute fifth.
                }
                else PhysicalRequestedGear=requested;
            }
            return mode!=0;
        }
        bool TransmissionPowerCanReleaseParking()
        {
            if(PhysicalModelActive&&PhysicalAutomatic&&!PhysicalRequestedGear.HasValue)
            {
                // Keep an ALREADY-APPLIED physical parking hold during finite
                // starting-ratio selection and engine/clutch take-up. This does
                // not apply a new latch or clamp a moving body.
                int startGear=pedals.Power<0?-1:1;var a=physicalMotion.AutomaticShift;
                if(!PhysicalEngineRunning||PhysicalGear!=startGear||a.Active||a.Failed||physicalMotion.ShiftRemaining>0)return false;
                double direction=startGear<0?-1:1;
                double wheelForce=direction*physicalStep.ClutchTorqueNm*physicalConfig.Ratio(PhysicalGear)*.92/physicalConfig.Radius;
                double uphillLoad=Mathf.Max(0,(float)(-direction*Vector3.Dot(Physics.gravity,transform.forward)*Body.mass));
                // Actual completed clutch torque, conservative shaft efficiency,
                // and measured body grade decide release; torque curve/grip stay unchanged.
                return wheelForce>System.Math.Max(1,uphillLoad);
            }
            if(!physicalHumanTransmissionOwned||physicalHumanTransmissionMode==0)return true;
            if(PhysicalGear==0||PhysicalRequestedGear==0)return false;
            return PhysicalClutchAssistance||PhysicalClutchEngagement>.1f;
        }
    }
}
