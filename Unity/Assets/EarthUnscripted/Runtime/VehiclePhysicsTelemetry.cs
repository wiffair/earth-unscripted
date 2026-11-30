using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    // Functional QA capture. Serialization cost is visible test overhead, not a perf benchmark.
    public static class VehiclePhysicsTelemetry
    {
        public static JObject Capture(VehicleController car)
        {
            var state=car.SnapshotPhysicalState();
            if(state==null)return new JObject{["modelActive"]=false,["setupIdentity"]=car.PhysicalSetupIdentity,["tyres"]=JValue.CreateNull()};
            var contact=car.CaptureAdaptiveBrakingObservation(false,false,false,false,0);
            var tyres=new JArray();
            for(int i=0;i<4;i++)
            {
                var t=state.tyres[i];var w=i==0?contact.Wheel0:i==1?contact.Wheel1:i==2?contact.Wheel2:contact.Wheel3;var applied=car.PhysicalAppliedTangentForceN[i];tyres.Add(new JObject{
                    ["solverLocalContactLongMps"]=w.ContactSpeed,["solverLocalContactLatMps"]=w.LateralContactSpeed,["solverRadiusM"]=w.Radius,
                    ["actualAppliedTangentForceWorldN"]=new JArray(applied.x,applied.y,applied.z),["wheel"]=i,["compound"]=t.compound.ToString(),["tread"]=t.tread.ToString(),
                    ["temperatureC"]=t.temperatureC,["wearFraction"]=t.wear,["coldTargetPressureKpa"]=t.coldPressureKpa,
                    ["gaugePressureKpa"]=t.GaugePressureKpa,["gasFraction"]=t.gasFraction,["punctured"]=t.punctured,
                    ["grounded"]=car.WheelGrounded[i],["surface"]=car.ContactSurfaceNames[i],
                    ["omegaRadiansPerSecond"]=car.PhysicalWheelOmega[i],["signedLongitudinalSlipRatio"]=car.PhysicalLongitudinalSlip[i],["poweredSlipForLegacyConsumers"]=car.WheelSlip[i],
                    ["longitudinalForceN"]=car.PhysicalLongitudinalForce[i],["lateralForceN"]=car.PhysicalLateralForce[i],
                    ["normalLoadN"]=car.PhysicalNormalLoad[i],["mu"]=car.PhysicalTyreMu[i],
                    ["meanContactCapacityN"]=car.PhysicalMeanContactCapacityN[i],
                    ["brakePressureNormalized"]=car.PhysicalBrakePressure[i],["serviceBrakeTorqueNm"]=car.PhysicalServiceBrakeTorqueNm[i],["ABSIntervening"]=car.PhysicalABSIntervening[i],
                    ["slipWorkJPreviousStep"]=car.PhysicalSlipWorkJ[i]});
            }
            return new JObject{["solverContactEvidenceMeaning"]="Completed local solver speeds/radius; qualification flags deliberately unset in generic snapshot. Raw actual contact evidence, not inferred ground velocity.",["modelActive"]=car.PhysicalModelActive,["setupIdentity"]=car.PhysicalSetupIdentity,
                ["downforceCoefficientN_per_mps2"]=car.PhysicalDownforceCoefficient,["aeroForceCoefficientK_N_per_mps2"]=car.PhysicalAeroForceCoefficient,["aeroScope"]="One effective force coefficient; includes declared fixed-reference density/area. Imported values provisional assumptions, not measured Cd or a second rolling/body force.",["massKg"]=car.Body.mass,["appliedFrontSteeringDegrees"]=car.Steering,["steeringMeaning"]="Controller front-wheel angle relative to body, used by the physical contact frame; distinct from driver input or external hardware measurement",["factoryABS"]=car.PhysicalABSFactoryEnabled,["absHardwareFitted"]=car.PhysicalABSHardwareFitted,["absDisabledByDriver"]=car.PhysicalABSDisabledByDriver,["effectiveABS"]=car.PhysicalABSEnabled,["frontServiceBrakeBias"]=car.PhysicalFrontBrakeBias,
                ["engineRpm"]=car.PhysicalEngineRpm,["gear"]=car.PhysicalGear,["automaticShift"]=car.CaptureAutomaticShiftTelemetry(),
                ["clutchTorqueNm"]=car.PhysicalClutchTorqueNm,["shaftTorqueNm"]=car.PhysicalShaftTorqueNm,
                ["physicalGripMultiplier"]=car.PhysicalGripMultiplier,["workJPreviousStep"]=new JObject{
                    ["combustion"]=car.PhysicalCombustionWorkJ,["engineDragLoss"]=car.PhysicalEngineDragLossJ,["clutchHeat"]=car.PhysicalClutchHeatJ,
                    ["transmissionLoss"]=car.PhysicalTransmissionLossJ,["differentialLoss"]=car.PhysicalDifferentialLossJ,["brakeHeat"]=car.PhysicalBrakeHeatJ,["rollingHeat"]=car.PhysicalRollingHeatJ},["tyres"]=tyres};
        }
    }
}
