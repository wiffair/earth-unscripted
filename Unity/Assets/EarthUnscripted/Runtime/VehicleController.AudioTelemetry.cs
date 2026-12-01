namespace EarthUnscripted
{
    public sealed partial class VehicleController
    {
        // Allocation-free, read-only completed physical outputs for the MAIN audio-control thread.
        // Audio DSP receives only scalar latches; it never reads Unity objects or controller state.
        public Core.PhysicalAudioEngineFrame CapturePhysicalAudioEngine()
        {
            return new Core.PhysicalAudioEngineFrame{Rpm=PhysicalEngineRpm,CombustionCommand=(float)physicalStep.CombustionThrottleCommand,
                Running=physicalMotion.EngineRunning,Starter=physicalStep.StarterActive,Gear=physicalMotion.Gear};
        }
        public Core.PhysicalAudioWheelFrame CapturePhysicalAudioWheel(int i)
        {
            if(!PhysicalModelActive||i<0||i>3)return default;
            var c=physicalContacts[i];return new Core.PhysicalAudioWheelFrame{Grounded=c.Grounded,Abs=physicalStep.AbsIntervening[i],
                NormalLoadN=(float)c.NormalLoad,CapacityN=(float)physicalStep.MeanContactCapacityN[i],LongitudinalForceN=(float)physicalStep.LongitudinalForce[i],
                LateralForceN=(float)physicalStep.LateralForce[i],LongitudinalMps=(float)c.LongitudinalSpeed,LateralMps=(float)c.LateralSpeed,
                CircumferentialMps=(float)(physicalMotion.Omega[i]*PhysicalRadius(i)),SignedSlip=(float)physicalStep.SlipRatio[i],BodyLocalLateralMps=UnityEngine.Vector3.Dot(physicalForward[i]*(float)c.LongitudinalSpeed+physicalRight[i]*(float)c.LateralSpeed,transform.right)};
        }
    }
}
