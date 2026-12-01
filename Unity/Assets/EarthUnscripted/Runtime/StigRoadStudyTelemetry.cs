using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Functional-study overhead is the same for both engines. Raw100Hz control/contact/tyre trace.
    [DefaultExecutionOrder(300)]
    public sealed class StigRoadStudyTelemetry : MonoBehaviour
    {
        GameSession session;StigRoadDriverV2 driver;StreamWriter csv;string output;bool active,finished;double previousFrame,firstWall,firstFixed,previousFixed=-1,previousSpeed,previousAcceleration,holdStarted=-1,stationary,preparation,safety,driverHold,longestHold,focused,unfocused,worstFrame,absoluteJerk,controlVariation;int frames,rows,gaps;float oldSteer,oldThrottle,oldBrake;string holdCause;JArray holds=new JArray();long[] histogram=new long[1001];public bool HoldExceeded{get;private set;}bool fullscreenContinuous=true;double motorwayPeak,otherPeak,overspeedSeconds;public bool EvidenceValid=>gaps==0&&!HoldExceeded&&fullscreenContinuous&&ComparableRoadStudy.KnowledgeUnchanged;
        public float Station;public string CurrentHoldCause=>holdCause;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static string F(double n)=>n.ToString("R",Inv);
        static string S(string value)=>"\""+(value??"").Replace("\"","\"\"")+"\"";
        public void Bind(GameSession owner,StigRoadDriverV2 control)
        {
            if(active||!ComparableRoadStudy.Active||!owner||control==null)throw new InvalidOperationException("Explicit fresh road study telemetry required");session=owner;driver=control;
            output=Path.Combine(SinglePlayerBeta.VerificationOutput,"comparable-road-study");if(Directory.Exists(output))throw new IOException("Fresh road study telemetry output required");Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"identity.json"),new JObject{["study"]=ComparableRoadStudy.Identity,["driver"]=driver.Receipt,["physicalInitialState"]=VehiclePhysicsTelemetry.Capture(owner.Car),["absoluteMeasurementStartTime"]=Time.timeAsDouble,["absoluteMeasurementStartFixedTime"]=Time.fixedTimeAsDouble,["actualSignalPhaseClock"]=driver.ControlSafety.Diagnostic(),["clockSemantics"]="FixedUpdate order300 observes the previous simulation result and current ordinary command for the next simulation. CSV has one row per actual100Hz callback. Update frame intervals/holds use wall time; full audit overhead is included."}.ToString());
            if(!DriveTimeOnlyMode.Enabled)
            {
            csv=new StreamWriter(Path.Combine(output,"physics100Hz.csv"));string header="fixed_seconds,wall_seconds,absolute_time,absolute_fixed_time,station,x,y,z,speed,steer,throttle,brake,handbrake,target,line_error,heading_error_rad,curvature,sideslip_rad,aim_x,aim_y,aim_z,grip,contacts,streaming_brake,streaming_limit,engine_rpm,gear,frame,focused,fullscreen,road_kind,driver_cap_mps,source_control_target,source_control_id,source_control_reason,source_control_phase,hold_cause";
            for(int i=0;i<4;i++)header+=$",w{i}_omega,w{i}_slip,w{i}_fx,w{i}_fy,w{i}_load,w{i}_mu,w{i}_temp,w{i}_wear,w{i}_pressure,w{i}_punctured,w{i}_grounded,w{i}_surface,w{i}_cx,w{i}_cy,w{i}_cz,w{i}_nx,w{i}_ny,w{i}_nz,w{i}_mean_capacity_N,w{i}_brake_pressure,w{i}_service_brake_Nm,w{i}_ABS_intervening";csv.WriteLine(header+",applied_front_steering_deg");
            }
            previousFrame=firstWall=Time.realtimeSinceStartupAsDouble;firstFixed=Time.fixedTimeAsDouble;active=true;
        }
        void Update()
        {
            if(!active||finished)return;if(DriveTimeOnlyMode.Enabled){UpdateTimeOnly();return;}double now=Time.realtimeSinceStartupAsDouble,dt=Math.Max(0,now-previousFrame);previousFrame=now;frames++;double ms=dt*1000;worstFrame=Math.Max(worstFrame,ms);histogram[Math.Min(1000,(int)ms)]++;if(Application.isFocused)focused+=dt;else unfocused+=dt;
            fullscreenContinuous&=Screen.fullScreen;bool motorway=session.CurrentRoad?.kind=="motorway";double mph=session.Car.AbsoluteSpeed/.44704;if(motorway)motorwayPeak=Math.Max(motorwayPeak,mph);else otherPeak=Math.Max(otherPeak,mph);if(mph>(motorway?100:70)+.5)overspeedSeconds+=dt;
            bool stopped=session.Car.AbsoluteSpeed<.25f;
            string cause=stopped?(session.Car.StreamingBrake||session.World.AutomaticWorld.PreparationSpeedLimitMph<1?"preparation/support safety":driver.LastCommand.LiveSafety?"driver safety response":"driver/traffic hold"):null;
            if(stopped){stationary+=dt;if(cause=="preparation/support safety")preparation+=dt;else if(cause=="driver safety response")safety+=dt;else driverHold+=dt;if(holdStarted<0){holdStarted=now-dt;holdCause=cause;}longestHold=Math.Max(longestHold,now-holdStarted);HoldExceeded=now-holdStarted>600;}
            else if(holdStarted>=0)CloseHold(now);
            if(frames%60==0||HoldExceeded){csv?.Flush();File.WriteAllText(Path.Combine(output,"heartbeat.json"),new JObject{["wallSeconds"]=now-firstWall,["station"]=Station,["speedMps"]=session.Car.AbsoluteSpeed,["holdSeconds"]=holdStarted<0?0:now-holdStarted,["holdCause"]=holdCause,["preparationStatus"]=session.World.AutomaticWorld.Status,["sourceControl"]=driver.ControlSafety.Diagnostic(),["holdExceeded600s"]=HoldExceeded,["physicsRows"]=rows,["fixedGapCount"]=gaps,["fullscreen"]=Screen.fullScreen,["focused"]=Application.isFocused}.ToString());}
        }
        void CloseHold(double now){holds.Add(new JObject{["startWallSeconds"]=holdStarted-firstWall,["endWallSeconds"]=now-firstWall,["seconds"]=now-holdStarted,["initialCause"]=holdCause,["finalPreparationStatus"]=session.World.AutomaticWorld.Status});holdStarted=-1;holdCause=null;}
        void FixedUpdate()
        {
            if(!active||finished)return;
            if(DriveTimeOnlyMode.Enabled){double current=Time.fixedTimeAsDouble;if(previousFixed>=0&&Math.Abs(current-previousFixed-Time.fixedDeltaTime)>.00001)gaps++;previousFixed=current;rows++;return;}
            var c=session.Car;double fixedNow=Time.fixedTimeAsDouble,dt=previousFixed<0?Time.fixedDeltaTime:fixedNow-previousFixed;
            if(previousFixed>=0&&Math.Abs(dt-Time.fixedDeltaTime)>.00001)gaps++;
            double acceleration=(c.AbsoluteSpeed-previousSpeed)/Math.Max(.0001,dt);if(previousFixed>=0)absoluteJerk+=Math.Abs(acceleration-previousAcceleration);previousAcceleration=acceleration;previousSpeed=c.AbsoluteSpeed;previousFixed=fixedNow;
            controlVariation+=Math.Abs(session.Input.Steer-oldSteer)+Math.Abs(session.Input.Throttle-oldThrottle)+Math.Abs(session.Input.Brake-oldBrake);oldSteer=session.Input.Steer;oldThrottle=session.Input.Throttle;oldBrake=session.Input.Brake;
            var p=c.Body.position;var state=c.SnapshotPhysicalState();string row=string.Join(",",new[]{F(fixedNow-firstFixed),F(Time.realtimeSinceStartupAsDouble-firstWall),F(Time.timeAsDouble),F(Time.fixedTimeAsDouble),F(Station),F(p.x),F(p.y),F(p.z),F(c.AbsoluteSpeed),F(session.Input.Steer),F(session.Input.Throttle),F(session.Input.Brake),F(session.Input.Handbrake),F(driver.LastCommand.Target),F(driver.LastLineError),F(driver.LastHeading),F(driver.LastCurvature),F(driver.LastSideslip),F(driver.LastAim.x),F(driver.LastAim.y),F(driver.LastAim.z),F(c.PhysicalGripMultiplier),c.WheelGrounded.Count(x=>x).ToString(Inv),c.StreamingBrake?"1":"0",F(c.StreamingSpeedLimit),F(c.PhysicalEngineRpm),c.PhysicalGear.ToString(Inv),Time.frameCount.ToString(Inv),Application.isFocused?"1":"0",Screen.fullScreen?"1":"0",session.CurrentRoad?.kind??"unknown",F(RoadStudy.StigRoadPolicy.RoadCapMps(session.CurrentRoad?.kind)),F(driver.ControlSafety.LastTarget),S(driver.ControlSafety.LastControl),S(driver.ControlSafety.LastReason),driver.ControlSafety.LastPhase.ToString(Inv),holdCause??""});
            for(int i=0;i<4;i++){var t=state.tyres[i];row+=","+string.Join(",",new[]{F(c.PhysicalWheelOmega[i]),F(c.PhysicalLongitudinalSlip[i]),F(c.PhysicalLongitudinalForce[i]),F(c.PhysicalLateralForce[i]),F(c.PhysicalNormalLoad[i]),F(c.PhysicalTyreMu[i]),F(t.temperatureC),F(t.wear),F(t.GaugePressureKpa),t.punctured?"1":"0",c.WheelGrounded[i]?"1":"0",S(c.ContactSurfaceNames[i]),F(c.ContactPoints[i].x),F(c.ContactPoints[i].y),F(c.ContactPoints[i].z),F(c.ContactNormals[i].x),F(c.ContactNormals[i].y),F(c.ContactNormals[i].z),F(c.PhysicalMeanContactCapacityN[i]),F(c.PhysicalBrakePressure[i]),F(c.PhysicalServiceBrakeTorqueNm[i]),c.PhysicalABSIntervening[i]?"1":"0"});}row+=","+F(c.Steering);csv.WriteLine(row);rows++;if(rows%100==0)csv.Flush();
        }
        int Percentile(double fraction){if(frames==0)return -1;long n=0;for(int i=0;i<histogram.Length;i++){n+=histogram[i];if(n>=frames*fraction)return i;}return -1;}
        public JObject End(string outcome)
        {
            if(finished)return File.Exists(Path.Combine(output,"summary.json"))?JObject.Parse(File.ReadAllText(Path.Combine(output,"summary.json"))):null;
            if(!active)return null;if(DriveTimeOnlyMode.Enabled)return EndTimeOnly(outcome);finished=true;double now=Time.realtimeSinceStartupAsDouble;if(holdStarted>=0)CloseHold(now);csv?.Flush();csv?.Dispose();csv=null;
            var summary=new JObject{["outcome"]=outcome,["identity"]=ComparableRoadStudy.Identity,["driver"]=driver.Receipt,["elapsedDrivingWallSeconds"]=now-firstWall,["elapsedDrivingSimulationSeconds"]=Time.fixedTimeAsDouble-firstFixed,["stationaryWallSeconds"]=stationary,["preparationHoldWallSeconds"]=preparation,["safetyHoldWallSeconds"]=safety,["driverOrTrafficHoldWallSeconds"]=driverHold,["longestStationaryHoldSeconds"]=longestHold,["holds"]=holds,["holdExceeded600s"]=HoldExceeded,["frameCount"]=frames,["p50FrameMsBin"]=Percentile(.5),["p95FrameMsBin"]=Percentile(.95),["p99FrameMsBin"]=Percentile(.99),["worstFrameMs"]=worstFrame,["frameHistogramMilliseconds"]=JArray.FromObject(histogram),["focusedSeconds"]=focused,["unfocusedSeconds"]=unfocused,["physicsRows"]=rows,["fixedGapCount"]=gaps,["absoluteAccelerationVariationMps2"]=absoluteJerk,["ordinaryInputTotalVariation"]=controlVariation,["physicalFinalState"]=VehiclePhysicsTelemetry.Capture(session.Car),["knowledgeSeedUnchanged"]=ComparableRoadStudy.KnowledgeUnchanged,["evidenceValid"]=EvidenceValid,["fullscreenContinuous"]=fullscreenContinuous,["peakMotorwayMph"]=motorwayPeak,["peakOtherRoadMph"]=otherPeak,["physicalSecondsOverRoadCapPlusPointFiveMph"]=overspeedSeconds,["finalSourceControl"]=driver.ControlSafety.Diagnostic(),["measurementLimitations"]="Wall stationary threshold0.25m/s. Hold cause describes observed controls/readiness, not proof of root cause. Jerk statistic is total acceleration variation; raw trace needed for time-normalized comparisons. Full100Hz serialization overhead is included equally; this is not an uninstrumented product performance result."};
            File.WriteAllText(Path.Combine(output,"summary.json"),summary.ToString());return summary;
        }
        double nextTimeOnlyHeartbeat;
        void UpdateTimeOnly()
        {
            double now=Time.realtimeSinceStartupAsDouble,dt=Math.Max(0,now-previousFrame);previousFrame=now;
            if(Application.isFocused)focused+=dt;else unfocused+=dt;fullscreenContinuous&=Screen.fullScreen;
            bool stopped=session.Car.AbsoluteSpeed<.25f;
            string cause=stopped?(session.Car.StreamingBrake||session.World.AutomaticWorld.PreparationSpeedLimitMph<1?"preparation/support safety":driver.LastCommand.LiveSafety?"driver safety response":"driver/traffic hold"):null;
            if(stopped){if(holdStarted<0){holdStarted=now-dt;holdCause=cause;}HoldExceeded=now-holdStarted>600;}else{holdStarted=-1;holdCause=null;}
            if(now>=nextTimeOnlyHeartbeat||HoldExceeded)
            {
                nextTimeOnlyHeartbeat=now+2;
                File.WriteAllText(Path.Combine(output,"heartbeat.json"),new JObject{["timeOnly"]=true,["wallSeconds"]=now-firstWall,["station"]=Station,["speedMps"]=session.Car.AbsoluteSpeed,["holdSeconds"]=holdStarted<0?0:now-holdStarted,["holdCause"]=holdCause,["holdExceeded600s"]=HoldExceeded,["fullscreen"]=Screen.fullScreen,["focused"]=Application.isFocused}.ToString());
            }
        }
        JObject EndTimeOnly(string outcome)
        {
            finished=true;double now=Time.realtimeSinceStartupAsDouble;
            var summary=new JObject{["timeOnly"]=true,["outcome"]=outcome,["elapsedDrivingWallSeconds"]=now-firstWall,["unfocusedSeconds"]=unfocused,["fullscreenContinuous"]=fullscreenContinuous,["fixedGapCount"]=gaps,["holdExceeded600s"]=HoldExceeded,["evidenceValid"]=EvidenceValid,["knowledgeSeedUnchanged"]=ComparableRoadStudy.KnowledgeUnchanged,["measurementLimitations"]="Drive time only. No100HzCSV, frame histograms, tyre snapshots, sampled performance statistics or periodic diagnostic reports. Minimal focus/fixed-callback/600s-hold/liveness validity checks retained; ordinary driving, physical collision and support safety unchanged."};
            File.WriteAllText(Path.Combine(output,"summary.json"),summary.ToString());return summary;
        }
        void OnDestroy(){if(active&&!finished)End("interrupted; no completion claim");}
    }
}
