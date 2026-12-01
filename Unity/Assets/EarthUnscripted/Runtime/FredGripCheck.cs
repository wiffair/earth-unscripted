using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// One unmeasured familiarisation check through ordinary pedals. Waits for
    /// straight supported pavement, builds power, then progressively applies the
    /// brakes. The driver's existing delayed-motion observer learns from actual
    /// demand and felt ABS; this owner never reads contact friction or sets grip.
    /// This is a dry initial check, not qualification of every tyre/weather state.
    /// </summary>
    internal sealed class FredGripCheck
    {
        enum Phase { SeekingStraight, Acceleration, Braking, Complete }
        const float TestSpeedMps = 24;
        const float FinishSpeedMps = 9;
        const float MaximumWaitSeconds = 150;
        const float WarmupStraightHeadingToleranceDegrees = 2;
        Phase phase;
        float elapsedSeconds, phaseSeconds;
        int interruptions;
        string reason = "waiting for straight supported pavement";
        public bool Finished => phase == Phase.Complete;
        public bool Qualified { get; private set; }
        public float TargetMps => phase == Phase.Braking ? FinishSpeedMps : TestSpeedMps;

        internal static bool Straight(RoutePath route, float station)
        {
            var forward = route.PlanarForward(station);
            return Math.Abs(Vector3.SignedAngle(forward, route.PlanarForward(station + 35), Vector3.up)) < 4
                && Math.Abs(Vector3.SignedAngle(forward, route.PlanarForward(station + 75), Vector3.up)) < 6;
        }

        // Begin familiarisation on a straight that has room for the power/brake
        // check. Starting in the final corner made a new low-clearance car tackle
        // kerbs before it had any chance to inspect its braking/traction response.
        internal static float StartStation(RoutePath route, float preferredMetres)
        {
            for(float advance=0;advance<route.Length;advance+=10)
            {
                float candidate=Mathf.Repeat(preferredMetres+advance,route.Length);
                var forward=route.PlanarForward(candidate);
                bool straight=true;
                for(float ahead=25;ahead<=200;ahead+=25)
                    straight&=Mathf.Abs(Vector3.SignedAngle(forward,route.PlanarForward(candidate+ahead),Vector3.up))<WarmupStraightHeadingToleranceDegrees;
                if(straight)return candidate;
            }
            return preferredMetres;
        }

        public bool Apply(GameSession session, RoutePath route, float station, float deltaSeconds,
            ref float throttle, ref float brake)
        {
            if (Finished) return false;
            elapsedSeconds += deltaSeconds;
            if (elapsedSeconds > MaximumWaitSeconds)
            {
                phase = Phase.Complete;
                reason = "check deferred: suitable straight window not completed; grip remains uncertain";
                return false;
            }
            var car = session.Car;
            bool safeWindow = car.FredSettledTyreContacts && !car.StreamingBrake && car.Damage < .001f
                && Math.Abs(car.Body.angularVelocity.y) < .18f && Straight(route, station);
            if (!safeWindow)
            {
                if (phase != Phase.SeekingStraight) interruptions++;
                phase = Phase.SeekingStraight;
                phaseSeconds = 0;
                reason = "waiting for straight supported pavement";
                return false;
            }
            if (phase == Phase.SeekingStraight)
            {
                if (car.Speed < 6 || car.Speed > 32) return false;
                phase = Phase.Acceleration;
                phaseSeconds = 0;
            }
            phaseSeconds += deltaSeconds;
            if (phase == Phase.Acceleration)
            {
                reason = "unmeasured progressive power check";
                throttle = Mathf.Lerp(.2f, .7f, Mathf.Clamp01(phaseSeconds));
                brake = 0;
                if (car.Speed < TestSpeedMps && phaseSeconds < 8) return true;
                phase = Phase.Braking;
                phaseSeconds = 0;
            }
            reason = "unmeasured progressive braking/ABS check";
            throttle = 0;
            brake = Mathf.Lerp(.25f, .8f, Mathf.Clamp01(phaseSeconds / 1.2f));
            if (car.Speed > FinishSpeedMps && phaseSeconds < 5) return true;
            Qualified = car.Speed <= FinishSpeedMps && phaseSeconds >= .4f;
            phase = Phase.Complete;
            reason = Qualified ? "power and braking checks completed; ordinary hot-lap driving"
                : "braking check incomplete; empirical grip remains uncertain";
            brake = 0;
            return true;
        }

        public JObject Export() => new JObject
        {
            ["phase"] = phase.ToString(), ["finished"] = Finished, ["qualified"] = Qualified,
            ["seconds"] = elapsedSeconds, ["interruptions"] = interruptions, ["reason"] = reason,
            ["normalPedalsOnly"] = true, ["exactFrictionRead"] = false
        };
    }
}
