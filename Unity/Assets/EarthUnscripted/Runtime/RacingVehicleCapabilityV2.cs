using UnityEngine;
namespace EarthUnscripted {
// Future RPM/gear/clutch powertrains implement this wheel-level contract. No car forces are written here.
public interface IRacingVehicleCapabilityV2 {
 float MassKg{get;}float WheelbaseMetres{get;}float HalfBodyWidthMetres{get;}
 float SpeedLimitMps{get;}float SteeringRateRadiansPerSecond{get;}float LinearDampingPerSecond{get;}float AeroForceCoefficient{get;}float DownforceCoefficient{get;}
 float SteeringLimitRadians(float speedMps);float DriveForceNewtons(float speedMps);float BrakeForcePerUnitNewtons{get;}
}
public sealed class BrookVehicleCapabilityV2 : IRacingVehicleCapabilityV2 {
 readonly VehicleController car;readonly PhysicalCapabilitySnapshot physical;public BrookVehicleCapabilityV2(VehicleController car){this.car=car;if(car.PhysicalModelActive)physical=car.CapturePhysicalCapability();}
 public float MassKg=>car.Body.mass;public float WheelbaseMetres=>car.Metrics.Wheelbase;public float HalfBodyWidthMetres=>car.Metrics.Track*.5f+.45f;
 public float LinearDampingPerSecond=>car.Body.linearDamping;
 public float AeroForceCoefficient=>physical!=null?physical.AeroForceCoefficient:car.PhysicalAeroForceCoefficient;
 public float DownforceCoefficient=>car.PhysicalDownforceCoefficient;
 public float SpeedLimitMps=>car.SpeedLimit;public float SteeringRateRadiansPerSecond=>(!car.NetworkDriven&&car.Input!=null&&car.Input.Profile!=null&&car.Input.Profile.wheelEnabled?240:90)*Mathf.Deg2Rad;
 public float SteeringLimitRadians(float speed)=>car.DriverSteeringLimitDegrees(speed)*Mathf.Deg2Rad;
 public float DriveForceNewtons(float speed)=>physical!=null?physical.DriveForceNewtons(speed):8600*car.PowerFactor*(1-car.Damage*.005f)*Mathf.Clamp01(1-Mathf.Abs(speed)/Mathf.Max(1,car.SpeedLimit));
 public float BrakeForcePerUnitNewtons=>physical!=null?physical.BrakeForcePerUnitNewtons:34000*car.BrakeFactor;
}}
