using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class RacingDriverV2
    {
        readonly FredSteeringLoadObserver steeringLoad = new FredSteeringLoadObserver();
        static readonly bool SteeringAuditRequested = Array.IndexOf(Environment.GetCommandLineArgs(), "-earthUnscriptedFredSteeringAudit") >= 0;
        bool auditTrajectoryWritten;
        JObject steeringAudit;

        Sense SenseAt(double wanted)
        {
            int index = 0;
            while (index + 1 < history.Count && history[index + 1].Time <= wanted) index++;
            var a = history[index];
            if (index + 1 >= history.Count || wanted <= a.Time) return a;
            var b = history[index + 1];
            float t = Mathf.Clamp01((float)((wanted - a.Time) / (b.Time - a.Time)));
            return new Sense
            {
                Time = a.Time + (b.Time - a.Time) * t, P = Vector3.Lerp(a.P, b.P, t),
                V = Vector3.Lerp(a.V, b.V, t), Forward = Vector3.Slerp(a.Forward, b.Forward, t).normalized,
                Yaw = Mathf.Lerp(a.Yaw, b.Yaw, t), Steering = Mathf.Lerp(a.Steering, b.Steering, t),
                Beta = FredRecoveryMotion.InterpolateAngle(a.Beta, b.Beta, t), Rear = Mathf.Lerp(a.Rear, b.Rear, t),
                Command = a.Command, Lat = Mathf.Lerp(a.Lat, b.Lat, t), Long = Mathf.Lerp(a.Long, b.Long, t),
                TyreEvidenceUsable = a.TyreEvidenceUsable && b.TyreEvidenceUsable,
                PoweredSlip = Mathf.Lerp(a.PoweredSlip, b.PoweredSlip, t),
                BrakingAtLimit = a.BrakingAtLimit && b.BrakingAtLimit, Contacts = a.Contacts,
                Traction = Earth33.DriverResponse.OrdinaryTractionObservation.Between(a.Traction, b.Traction, t),
                Feel = new SteeringFeelObservation
                {
                    Loaded = a.Feel.Loaded && b.Feel.Loaded,
                    EffortNm = Mathf.Lerp(a.Feel.EffortNm, b.Feel.EffortNm, t),
                    FrontLoadN = Mathf.Lerp(a.Feel.FrontLoadN, b.Feel.FrontLoadN, t),
                    SlipAngleRadians = Mathf.Lerp(a.Feel.SlipAngleRadians, b.Feel.SlipAngleRadians, t),
                    SteeringRadians = Mathf.Lerp(a.Feel.SteeringRadians, b.Feel.SteeringRadians, t),
                    SpeedMps = Mathf.Lerp(a.Feel.SpeedMps, b.Feel.SpeedMps, t)
                }
            };
        }

        // Anchor position/heading to delayed vision, then integrate only the
        // intervening fast motion observations. Do not substitute current GPS
        // position or extrapolate a noisy lateral acceleration for the full
        // visual reaction interval.
        void AdvanceVisualAnchor(Sense visual, Sense feel, out Vector3 position, out float heading)
        {
            position = visual.P;
            heading = Mathf.Atan2(visual.Forward.x, visual.Forward.z);
            double time = visual.Time;
            Vector3 velocity = visual.V;
            float yawRate = visual.Yaw;
            foreach (var sample in history)
            {
                if (sample.Time <= time || sample.Time > feel.Time) continue;
                float elapsed = (float)(sample.Time - time);
                position += (velocity + sample.V) * (.5f * elapsed);
                heading += (yawRate + sample.Yaw) * (.5f * elapsed);
                time = sample.Time; velocity = sample.V; yawRate = sample.Yaw;
            }
            float remaining = (float)Math.Max(0, feel.Time - time);
            position += (velocity + feel.V) * (.5f * remaining);
            heading += (yawRate + feel.Yaw) * (.5f * remaining);
            float lastAge = (float)Math.Max(0, clock - feel.Time);
            position += feel.V * lastAge;
            heading += feel.Yaw * lastAge;
        }

        void WriteTrajectoryAudit()
        {
            if (!SteeringAuditRequested || auditTrajectoryWritten || !PrivateBetaProductRoot.Active) return;
            string folder = Path.Combine(SinglePlayerBeta.VerificationOutput, "fred-steering-audit");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "trajectory.json"), new JObject
            {
                ["points"] = new JArray(Array.ConvertAll(trajectory.Points, p => new JArray(p.x, p.y, p.z))),
                ["arc"] = JArray.FromObject(trajectory.Arc), ["curvature"] = JArray.FromObject(trajectory.Curvature),
                ["sourceStations"] = JArray.FromObject(trajectory.SourceStations), ["proof"] = trajectory.Proof.DeepClone()
            }.ToString());
            auditTrajectoryWritten = true;
        }
    }
}
