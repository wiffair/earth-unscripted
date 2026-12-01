using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        long physicalShiftObservedSequence;
        bool physicalShiftObservationComplete,physicalShiftObservedAutomatic,physicalShiftObservedRequestedAssistance,physicalShiftObservedClutchAssistance,physicalShiftObservedStart;
        int physicalShiftObservedHumanGear;string physicalShiftObservedRoutingIssue="";
        int? physicalShiftObservedRequestedGear;
        double physicalShiftObservedAt,physicalShiftObservedPower,physicalShiftObservedBrake,physicalShiftObservedHandbrake,physicalShiftObservedClutch;
        void InvalidatePhysicalShiftObservation(){physicalShiftObservationComplete=false;}
        void RecordPhysicalShiftObservation(float handbrake)
        {
            physicalShiftObservedSequence++;physicalShiftObservedAt=Time.fixedTimeAsDouble;
            physicalShiftObservedPower=pedals.Power;physicalShiftObservedBrake=pedals.Brake;physicalShiftObservedHandbrake=handbrake;
            physicalShiftObservedRequestedAssistance=PhysicalRequestedShiftAssistance;physicalShiftObservedClutchAssistance=PhysicalClutchAssistance;physicalShiftObservedStart=PhysicalStartRequested;physicalShiftObservedHumanGear=physicalHumanRequestedGear;physicalShiftObservedRoutingIssue=physicalTransmissionRoutingIssue;
            physicalShiftObservedAutomatic=PhysicalAutomatic;physicalShiftObservedRequestedGear=PhysicalRequestedGear;physicalShiftObservedClutch=PhysicalClutchEngagement;
            physicalShiftObservationComplete=true;
        }
        void ResetPhysicalShiftObservation(){physicalShiftObservedSequence=0;physicalShiftObservationComplete=false;}
        // Read-only completed controller-step packet. Driver servo and combustion command
        // are distinct: automatic matching may open the throttle with zero driver power.
        public JObject CaptureAutomaticShiftTelemetry()
        {
            if(!PhysicalModelActive)return new JObject{["recipe"]=Core.PhysicalAutomaticShiftCoordinator.Recipe,["known"]=false,["reason"]="physical model inactive"};
            var a=physicalMotion.AutomaticShift;
            return new JObject{
                ["recipe"]=Core.PhysicalAutomaticShiftCoordinator.Recipe,["known"]=physicalShiftObservationComplete,
                ["completedControllerSequence"]=physicalShiftObservedSequence,["completedControllerFixedSeconds"]=physicalShiftObservedAt,["captureFixedSeconds"]=Time.fixedTimeAsDouble,
                ["automaticEnabledAtStep"]=physicalShiftObservedAutomatic,["requestedShiftAssistanceAtStep"]=physicalShiftObservedRequestedAssistance,["launchClutchAssistanceAtStep"]=physicalShiftObservedClutchAssistance,["starterRequestedAtStep"]=physicalShiftObservedStart,["humanRequestedGearAtStep"]=physicalShiftObservedHumanGear,["routingRefusalAtStep"]=physicalShiftObservedRoutingIssue,["requestedGearAtStep"]=physicalShiftObservedRequestedGear.HasValue?new JValue(physicalShiftObservedRequestedGear.Value):JValue.CreateNull(),
                ["driverClutchCommandAtStep"]=physicalShiftObservedClutch,["consumedDriverPower"]=physicalShiftObservedPower,["consumedDriverBrake"]=physicalShiftObservedBrake,["consumedHandbrakeIncludingParking"]=physicalShiftObservedHandbrake,
                ["driverThrottleServoEnd"]=physicalMotion.Throttle,["meanAutomaticBlipThrottle"]=physicalStep.AutomaticBlipThrottle,["meanCombustionThrottleCommand"]=physicalStep.CombustionThrottleCommand,["meanEffectiveClutchEngagement"]=physicalStep.EffectiveClutchEngagement,
                ["throttleMeaning"]="Time-weighted selected driver/blip command before idle-governor torque overlay; actual gross combustion torque and work are reported separately. DriverThrottleServoEnd is not the automatic blip.",
                ["gearEnd"]=physicalMotion.Gear,["pendingGearEnd"]=physicalMotion.PendingGear,["shiftRemainingEndSeconds"]=physicalMotion.ShiftRemaining,["phaseEnd"]=physicalStep.AutomaticShiftPhase.ToString(),
                ["automaticShiftObserved"]=physicalStep.AutomaticShiftObserved,["syncHolding"]=physicalStep.AutomaticSyncHolding,["failed"]=physicalStep.AutomaticShiftFailed,
                ["fromGear"]=physicalStep.AutomaticShiftFromGear,["toGear"]=physicalStep.AutomaticShiftToGear,["targetRpmEnd"]=physicalStep.AutomaticShiftTargetRpm,["errorRpmEnd"]=physicalStep.AutomaticShiftErrorRpm,
                ["elapsedEndSeconds"]=physicalStep.AutomaticShiftElapsedSeconds,["matchingEndSeconds"]=physicalStep.AutomaticShiftMatchingSeconds,["recoveryEndSeconds"]=physicalStep.AutomaticShiftRecoverySeconds,
                ["assistActiveEnd"]=a.Active,["downshiftEnd"]=a.Downshift,["failureLatchedEnd"]=a.Failed,
                ["engineOmegaEnd"]=physicalMotion.EngineOmega,["engineRpmEnd"]=physicalMotion.EngineOmega*30/Math.PI,["destinationActualShaftRpmEnd"]=Core.PhysicalAutomaticShiftCoordinator.ShaftOmega(physicalConfig,physicalMotion,physicalMotion.PendingGear)*30/Math.PI,
                ["engineRunning"]=physicalStep.EngineRunning,["engineStalled"]=physicalStep.EngineStalled,["stallOccurred"]=physicalStep.EngineStallOccurred,["starterActive"]=physicalStep.StarterActive,["starterTorqueNmMean"]=physicalStep.StarterTorqueNm,["starterWorkJ"]=physicalStep.StarterWorkJ,["rawManualMode"]=physicalStep.RawManualMode,["manualGearRequestRefused"]=physicalStep.ManualGearRequestRefused,["manualRequestedGear"]=physicalStep.ManualRequestedGear,["manualRefusalReason"]=physicalStep.ManualGearRefusalReason.ToString(),["wheelOmegaEnd"]=new JArray(physicalMotion.Omega),["grossCombustionTorqueNmMean"]=physicalStep.EngineTorqueNm,["clutchTorqueNmMean"]=physicalStep.ClutchTorqueNm,["shaftTorqueNmMean"]=physicalStep.ShaftTorqueNm,
                ["gearChoice"]=new JObject{["recipe"]=Core.PhysicalAutomaticGearChoice.Recipe,["reason"]=physicalMotion.AutomaticChoice.Reason,["requiredWheelForceN"]=physicalMotion.AutomaticChoice.RequiredForceNewtons,["candidateWheelForceN"]=physicalMotion.AutomaticChoice.SelectedForceNewtons},
                ["hardware"]=new JObject{["engineInertia"]=physicalConfig.EngineInertia,["wheelInertia"]=physicalConfig.WheelInertia,["clutchCapacityNm"]=physicalConfig.ClutchCapacityNm,["radiusM"]=physicalConfig.Radius,["frontDriveShare"]=physicalConfig.FrontShare,["ratios"]=new JArray(physicalConfig.Ratios),["finalDrive"]=physicalConfig.FinalDrive,["idleRpm"]=physicalConfig.IdleRpm,["limiterRpm"]=physicalConfig.LimiterRpm},
                ["workJCompletedControllerStep"]=new JObject{["combustion"]=physicalStep.CombustionWorkJ,["engineDrag"]=physicalStep.EngineDragLossJ,["clutchHeat"]=physicalStep.ClutchHeatJ,["transmission"]=physicalStep.TransmissionLossJ,["differential"]=physicalStep.DifferentialLossJ,["serviceBrake"]=physicalStep.BrakeHeatJ,["rolling"]=physicalStep.RollingHeatJ},
                ["scope"]="Completed physical controller step; direct read-only outputs, not internal clutch substep capture or a full energy audit. Body integration follows that step; existing enclosing observation timing remains authoritative."
            };
        }
    }
}
