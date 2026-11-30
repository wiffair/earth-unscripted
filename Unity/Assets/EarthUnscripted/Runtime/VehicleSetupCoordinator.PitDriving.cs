using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class VehicleSetupCoordinator
    {
        readonly List<Vector3> pitPath = new List<Vector3>();
        int pitWaypoint;
        bool pitTrip, passedBox;
        public bool DrivingPitRoute => pitTrip;

        /// <summary>Ordinary steering/pedal pit approach for an automated driver.
        /// Joins at the next forward entry; never teleports or changes body forces.
        /// Caller marks the service lap and suspends hot-lap learning. Human
        /// players receive the request/advice and drive the pit lane themselves.</summary>
        public bool TryPitDrive(RoutePath route, out SilverstoneComparisonCommand command)
        {
            command = default(SilverstoneComparisonCommand);
            if (!ai || !Bound || !session.Pits || route == null || (session.Network&&session.Network.Active)) return false;
            if (!HasPendingWork && !pitTrip) return false;
            if (pitPath.Count == 0 && !BuildPitPath(route)) return false;
            if (!pitTrip)
            {
                float entry = route.Closest(pitPath[0], out _, out _);
                float now = route.Closest(car.Body.position, out _, out _);
                float ahead = Mathf.Repeat(entry - now, route.Length);
                float distance = Vector3.Distance(car.Body.position, pitPath[0]);
                float signed=Core.DrivingMath.SignedRouteDelta(now,entry,route.Length);
                float headingAgreement=Vector3.Dot(car.Body.rotation*Vector3.forward,route.PlanarForward(entry));
                if(signed< -3||signed>25||distance>30||headingAgreement<.5f)return false;
                pitTrip = true; pitWaypoint = 0; passedBox = false;
            }
            if (Servicing)
            { command = new SilverstoneComparisonCommand { Steer = 0, Throttle = 0, Brake = 1, Handbrake = 1, TargetMps = 0 }; return true; }
            if (!HasPendingWork) passedBox = true;
            while (pitWaypoint < pitPath.Count - 1 && Vector3.Distance(car.Body.position, pitPath[pitWaypoint]) < 4)
            {
                // The box is a stop, not a waypoint that can be skipped at speed.
                if (!passedBox && Vector3.Distance(pitPath[pitWaypoint], session.Pits.Bay) < .2f) break;
                pitWaypoint++;
            }
            Vector3 delta = pitPath[pitWaypoint] - car.Body.position; delta.y = 0;
            float distanceToBox = Vector3.Distance(car.Body.position, session.Pits.Bay);
            bool atBoxWaypoint = Vector3.Distance(pitPath[pitWaypoint], session.Pits.Bay) < .2f;
            float target = atBoxWaypoint && !passedBox ? Mathf.Min(8, Mathf.Sqrt(6 * Mathf.Max(0, distanceToBox - .8f))) : 8;
            if (distanceToBox < 1.2f && !passedBox) target = 0;
            float bearing = Vector3.SignedAngle(car.Body.rotation * Vector3.forward, delta.normalized, Vector3.up) * Mathf.Deg2Rad;
            float steering = Mathf.Atan(2 * car.Metrics.Wheelbase * Mathf.Sin(bearing) / Mathf.Max(3, delta.magnitude));
            float limit = car.DriverSteeringLimitDegrees(car.AbsoluteSpeed) * Mathf.Deg2Rad;
            command = new SilverstoneComparisonCommand
            {
                Steer = Mathf.Clamp(steering / Mathf.Max(.01f, limit), -1, 1),
                Throttle = target > car.AbsoluteSpeed + .3f ? Mathf.Clamp((target - car.AbsoluteSpeed) * .15f,0,.3f) : 0,
                Brake = target < car.AbsoluteSpeed - .2f ? Mathf.Clamp((car.AbsoluteSpeed - target) * .15f,0,.4f) : target == 0 ? .3f : 0,
                Handbrake = target == 0 && car.AbsoluteSpeed < .5f ? 1 : 0,
                TargetMps = target
            };
            if (passedBox && pitWaypoint == pitPath.Count - 1 && delta.magnitude < 5)
            { pitTrip = false; pitPath.Clear(); return false; }
            return true;
        }
        public float PitApproachSpeedCap(RoutePath route)
        {
            if(!ai||!HasPendingWork||pitTrip||route==null)return float.PositiveInfinity;
            if(pitPath.Count==0&&!BuildPitPath(route))return float.PositiveInfinity;
            float entry=route.Closest(pitPath[0],out _,out _),current=route.Closest(car.Body.position,out _,out _);
            float ahead=Mathf.Repeat(entry-current,route.Length);
            return ahead<600?Mathf.Sqrt(64+10*Mathf.Max(0,ahead-20)):float.PositiveInfinity;
        }
        bool BuildPitPath(RoutePath route)
        {
            string id = route.Region.CircuitScenery?.PitRoadId ?? "fictional-pit-lane";
            var road = Array.Find(route.Region.roads, item => item.id == id);
            if (road?.points == null || road.points.Length < 2) return false;
            Vector3 bay = session.Pits.Bay;
            int closest = 0; float best = float.PositiveInfinity;
            for (int index = 0; index < road.points.Length; index++)
            {
                float distance = Vector3.SqrMagnitude(road.points[index] - bay);
                if (distance < best) { best = distance; closest = index; }
            }
            Vector3 forward = route.Region.CircuitScenery?.BayForward ?? route.Forward(route.Closest(bay, out _, out _));
            forward.y = 0; forward.Normalize();
            for (int index = 0; index < road.points.Length; index++)
            {
                if (index == closest)
                { pitPath.Add(bay - forward * 6); pitPath.Add(bay); pitPath.Add(bay + forward * 6); }
                else pitPath.Add(road.points[index]);
            }
            return true;
        }
    }
}
