using System;
using Newtonsoft.Json.Linq;
using EarthUnscripted.Core;
using UnityEngine;

namespace EarthUnscripted
{
    // Call only after the original large-progress-jump predicate fires.
    // Caller must retain every existing physical/track/checkpoint/distance guard.
    internal static class CircuitProjectionContinuity
    {
        // 2 mm covers float stations/coordinates (~1e-4 m here), not route movement.
        const double EpsilonMetres = .002;
        struct Foot { public double T, Station, Separation; }

        // Geometry proof is deliberately private. Only State.Observe can capture its inputs.
        static bool QualifyGeometry(RoutePath route, Snapshot beforePose, Snapshot afterPose,
            out JObject diagnostic)
        {
            Vector3 previous=beforePose.Position,current=afterPose.Position;
            float previousStation=beforePose.Raw,currentStation=afterPose.Raw;
            float moved=Vector3.Distance(previous,current);
            diagnostic = new JObject { ["kind"] = "adjacent_inner_bisector", ["qualified"] = false };

            if (route == null || route.Points == null || route.Points.Length < 3 ||
                !Finite(previousStation) || !Finite(currentStation) || !Finite(moved) || moved < 0 ||
                !Finite(previous) || !Finite(current)) return Reject(diagnostic, "nonfinite_or_missing_input");
            // A seam, reverse jump, or arbitrary wrap is deliberately not qualified.
            double delta = (double)currentStation - previousStation;
            if (delta <= 0) return Reject(diagnostic, "reverse_or_seam_transition");
            if (delta <= Math.Max(3, moved * 1.7 + 1)) return Reject(diagnostic, "not_a_large_jump");
            if (Math.Abs(Vector3.Distance(previous, current) - moved) > EpsilonMetres)
                return Reject(diagnostic, "movement_mismatch");
            int i = Segment(route, previousStation), j = Segment(route, currentStation);
            diagnostic["previousSegment"] = i; diagnostic["currentSegment"] = j;
            diagnostic["rawDeltaMetres"] = delta; diagnostic["movedMetres"] = moved;
            if (j != i + 1) return Reject(diagnostic, "not_forward_adjacent");
            Vector3 a = route.Points[i], v = route.Points[j], b = route.Points[j + 1];
            double ux = v.x - (double)a.x, uz = v.z - (double)a.z;
            double vx = b.x - (double)v.x, vz = b.z - (double)v.z;
            double hi = Math.Sqrt(ux * ux + uz * uz), hj = Math.Sqrt(vx * vx + vz * vz);
            if (hi <= EpsilonMetres || hj <= EpsilonMetres) return Reject(diagnostic, "degenerate_segment");
            ux /= hi; uz /= hi; vx /= hj; vz /= hj;
            double cross = ux * vz - uz * vx, dot = ux * vx + uz * vz;
            // This proof is for a proper local corner, never an opposed/retraced branch.
            if (dot <= 0 || Math.Abs(cross) < 1e-6) return Reject(diagnostic, "not_a_local_acute_turn");
            Foot before = Project(route, i, previous), after = Project(route, j, current);
            if (!Interior(before, hi) || !Interior(after, hj)) return Reject(diagnostic, "endpoint_projection");
            if (Math.Abs(before.Station - previousStation) > EpsilonMetres ||
                Math.Abs(after.Station - currentStation) > EpsilonMetres)
                return Reject(diagnostic, "station_projection_mismatch");
            double h0 = BisectorValue(previous, v, ux, uz, vx, vz);
            double h1 = BisectorValue(current, v, ux, uz, vx, vz);
            if (h0 * h1 > 0 || Math.Abs(h0 - h1) < 1e-9) return Reject(diagnostic, "no_bisector_crossing");
            double lambda = h0 / (h0 - h1);
            if (lambda < 0 || lambda > 1) return Reject(diagnostic, "crossing_outside_motion");
            // Unity interpolation preserves the exact coordinates used by subsequent projections;
            // millimetre allowance bounds its rounding, without widening movement tolerance.
            Vector3 x = Vector3.Lerp(previous, current, (float)lambda);
            Foot fi = Project(route, i, x), fj = Project(route, j, x);
            if (!Interior(fi, hi) || !Interior(fj, hj)) return Reject(diagnostic, "bisector_feet_not_interior");
            double signedI = -uz * (x.x - (double)v.x) + ux * (x.z - (double)v.z);
            double signedJ = -vz * (x.x - (double)v.x) + vx * (x.z - (double)v.z);
            if (signedI * cross <= 0 || signedJ * cross <= 0)
                return Reject(diagnostic, "not_inner_corner_bisector");
            if (Math.Abs(fi.Separation - fj.Separation) > EpsilonMetres)
                return Reject(diagnostic, "bisector_distance_mismatch");
            if (!GloballyLocal(route, previous, i, j, before.Separation) ||
                !GloballyLocal(route, current, i, j, after.Separation) ||
                !GloballyLocal(route, x, i, j, Math.Min(fi.Separation, fj.Separation)))
                return Reject(diagnostic, "nearer_or_tied_nonlocal_branch");
            // No generic body-centre width allowance. Establish actual sampled tyre legality
            // against these same TWO rendered white-line quads, including at the branch boundary.
            // A legal band on a remote crossing cannot qualify this local projection change.
            if(!MatchesPaintSource(route,i,j))return Reject(diagnostic,"route_paint_source_mismatch");
            var qa=PaintQuad(route,i);var qb=PaintQuad(route,j);
            if(!LocalTyreTouch(beforePose,afterPose,0,qa,qb)||!LocalTyreTouch(beforePose,afterPose,1,qa,qb)||
                !LocalTyreTouch(beforePose,afterPose,(float)lambda,qa,qb))
                return Reject(diagnostic,"no_known_local_legal_tyre_at_endpoint_or_bisector");
            double halfWidth = Math.Max(fi.Separation,fj.Separation); // actual observed radius, not widened road
            diagnostic["tyreBandQualification"]="known actual endpoint bands; interpolated rigid-body/local-band bisector witness; adjacent painted quads only";
            double ki = (route.DistanceAtPoint(i + 1) - (double)route.DistanceAtPoint(i)) / hi;
            double kj = (route.DistanceAtPoint(j + 1) - (double)route.DistanceAtPoint(j)) / hj;
            double k = Math.Max(ki, kj), jump = fj.Station - fi.Station;
            double angleBound = 2 * halfWidth * Math.Abs(cross) / (1 + dot) * k;
            double residual = delta - jump;
            diagnostic["bisectorFraction"] = lambda;
            diagnostic["bisectorSeparationMetres"] = Math.Max(fi.Separation, fj.Separation);
            diagnostic["projectionJumpMetres"] = jump;
            diagnostic["widthAngleJumpBoundMetres"] = angleBound;
            diagnostic["residualMetres"] = residual;
            diagnostic["residualBoundMetres"] = k * moved;
            diagnostic["floatingToleranceMetres"] = EpsilonMetres;
            if (jump <= 0 || jump > angleBound + EpsilonMetres ||
                Math.Abs(residual) > k * moved + EpsilonMetres)
                return Reject(diagnostic, "geometric_bound_failed");
            diagnostic["qualified"] = true; diagnostic["reason"] = "local_nearest_projection_branch_switch";
            return true;
        }
        // Each timing producer owns its own State. New car/route/pit mapping/recovery must
        // prime afresh. Proof endpoints are also checked by LapTracker, so stale state cannot
        // waive a different tracker transition.
        internal sealed class State
        {
            Snapshot prior;public CircuitTrackLimits.Observation CurrentLimits=>prior.Limits;bool primed;RoutePath lastRoute;VehicleController lastCar;
            public void Reset(){primed=false;lastRoute=null;lastCar=null;}
            public LapProjectionContinuity Observe(RoutePath route,VehicleController car,float rawStation,
                float mappedStation,bool pitMappingActive,float dt,out JObject diagnostic)
            {
                diagnostic=null;
                if(route==null||!car||!car.Body){Reset();return default;}
                Snapshot now=new Snapshot(car,route,rawStation,mappedStation,pitMappingActive);
                Snapshot before=prior;bool comparable=primed&&lastRoute==route&&lastCar==car;
                prior=now;primed=true;lastRoute=route;lastCar=car;
                if(!comparable)return default;
                float delta=now.Raw-before.Raw,moved=Vector3.Distance(before.Position,now.Position);
                if(Mathf.Abs(delta)<=Mathf.Max(3,moved*1.7f+1))return default;
                diagnostic=new JObject{["kind"]="actual_pose_local_painted_tyre_projection_continuity_v1",["qualified"]=false};
                var poseDiagnostic=diagnostic;void RejectPose(string reason){poseDiagnostic["reason"]=reason;}
                // No seam, pit mapping, unknown boundary, actual four-out endpoint, airborne,
                // nonfinite observation, or grossly discontinuous position/rotation qualifies.
                if(!Finite(dt)||dt<=0||dt>.11f){RejectPose("invalid_clock_step");return default;}
                if(!before.Finite||!now.Finite){RejectPose("nonfinite_actual_pose");return default;}
                if(before.Pit||now.Pit||Mathf.Abs(before.Raw-before.Mapped)>.002f||Mathf.Abs(now.Raw-now.Mapped)>.002f)
                {RejectPose("pit_mapping_or_main_station_mismatch");return default;}
                if(!before.Limits.Known||!now.Limits.Known||before.Limits.AllFourOutside||now.Limits.AllFourOutside)
                {RejectPose("unknown_or_all_four_outside");return default;}
                if(!before.Grounded||!now.Grounded){RejectPose("unsupported_endpoint");return default;}
                float speed=Mathf.Max(before.Velocity.magnitude,now.Velocity.magnitude);
                float movementBound=.05f+1.25f*speed*dt;
                float integrationResidual=(now.Position-before.Position-(before.Velocity+now.Velocity)*(.5f*dt)).magnitude;
                float integrationBound=.05f+dt*(now.Velocity-before.Velocity).magnitude;
                float rotation=Quaternion.Angle(before.Rotation,now.Rotation);
                float rotationBound=1+1.25f*Mathf.Rad2Deg*dt*Mathf.Max(before.AngularVelocity.magnitude,now.AngularVelocity.magnitude);
                diagnostic["movedMetres"]=moved;diagnostic["movementBoundMetres"]=movementBound;
                diagnostic["velocityIntegrationResidualMetres"]=integrationResidual;diagnostic["velocityIntegrationBoundMetres"]=integrationBound;
                diagnostic["rotationDegrees"]=rotation;diagnostic["rotationBoundDegrees"]=rotationBound;
                if(moved>movementBound||integrationResidual>integrationBound||rotation>rotationBound)
                {RejectPose("actual_body_motion_discontinuity");return default;}
                bool qualified=QualifyGeometry(route,before,now,out var geometry);
                diagnostic["geometry"]=geometry;diagnostic["qualified"]=qualified;
                diagnostic["reason"]=qualified?"strict_adjacent_local_branch_switch":"geometry_proof_failed";
                diagnostic["previousPose"]=before.Json();diagnostic["currentPose"]=now.Json();
                return qualified?new LapProjectionContinuity(before.Mapped,now.Mapped,dt):default;
            }
        }
        readonly struct Snapshot
        {
            public readonly Vector3 Position,Velocity,AngularVelocity;public readonly Quaternion Rotation;
            public readonly float Raw,Mapped;public readonly bool Grounded,Pit,Finite;
            public readonly CircuitTrackLimits.Observation Limits;
            public Snapshot(VehicleController car,RoutePath route,float raw,float mapped,bool pit)
            {Position=car.Body.position;Rotation=car.Body.rotation;Velocity=car.Body.linearVelocity;AngularVelocity=car.Body.angularVelocity;Raw=raw;Mapped=mapped;Pit=pit;Grounded=car.Grounded;Limits=CircuitTrackLimits.Observe(route,car);
             Finite=CircuitProjectionContinuity.Finite(Position)&&CircuitProjectionContinuity.Finite(Velocity)&&CircuitProjectionContinuity.Finite(AngularVelocity)&&CircuitProjectionContinuity.Finite(Raw)&&CircuitProjectionContinuity.Finite(Mapped)&&CircuitProjectionContinuity.Finite(Rotation.x)&&CircuitProjectionContinuity.Finite(Rotation.y)&&CircuitProjectionContinuity.Finite(Rotation.z)&&CircuitProjectionContinuity.Finite(Rotation.w);}
            public JObject Json()=>new JObject{["position"]=XYZ(Position),["velocity"]=XYZ(Velocity),["angularVelocity"]=XYZ(AngularVelocity),["rotation"]=new JArray(Rotation.x,Rotation.y,Rotation.z,Rotation.w),["rawStation"]=Raw,["mappedStation"]=Mapped,["pitMapping"]=Pit,["grounded"]=Grounded,["trackLimits"]=CircuitTrackLimits.Json(Limits)};
        }
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        static bool MatchesPaintSource(RoutePath route,int i,int j)
        {
            var source=route.Region?.route;if(source==null||source.Length!=route.Points.Length)return false;
            for(int k=Math.Max(0,i-1);k<=Math.Min(source.Length-1,j+2);k++)if((source[k]-route.Points[k]).sqrMagnitude>.00000001f)return false;
            return true;
        }
        static Vector3[] PaintQuad(RoutePath route,int i)
        {
            var p=route.Region.route;var a=p[i];var b=p[i+1];var forward=(b-a).normalized;
            var before=i>0?(a-p[i-1]).normalized:(p[p.Length-1]-p[p.Length-2]).normalized;
            var after=i+2<p.Length?(p[i+2]-b).normalized:(p[1]-p[0]).normalized;
            var x=Vector3.Cross(Vector3.up,(before+forward).normalized).normalized;
            var y=Vector3.Cross(Vector3.up,(forward+after).normalized).normalized;
            x/=Mathf.Max(.65f,Vector3.Dot(x,Vector3.Cross(Vector3.up,forward).normalized));
            y/=Mathf.Max(.65f,Vector3.Dot(y,Vector3.Cross(Vector3.up,forward).normalized));
            float extent=route.Region.roads[0].width*.5f-.08f;
            return new[]{a-x*extent,a+x*extent,b+y*extent,b-y*extent};
        }
        static bool LocalTyreTouch(Snapshot a,Snapshot b,float t,Vector3[] q,Vector3[] r)
        {
            var rotation=Quaternion.Slerp(a.Rotation,b.Rotation,t);var position=Vector3.Lerp(a.Position,b.Position,t);
            Vector3 Band(Vector3 x,Vector3 y)=>position+rotation*Vector3.Lerp(Quaternion.Inverse(a.Rotation)*(x-a.Position),Quaternion.Inverse(b.Rotation)*(y-b.Position),t);
            for(int i=0;i<4;i++)
            {
                var x=a.Limits.Wheel(i);var y=b.Limits.Wheel(i);if(!x.Known||!y.Known)return false;
                var first=Band(x.First,y.First);var second=Band(x.Second,y.Second);
                if(CircuitTrackLimits.BandTouchesQuad(first,second,q[0],q[1],q[2],q[3])||CircuitTrackLimits.BandTouchesQuad(first,second,r[0],r[1],r[2],r[3]))return true;
            }
            return false;
        }
        static bool Reject(JObject d, string reason) { d["reason"] = reason; return false; }
        static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        static bool Finite(Vector3 p) => Finite(p.x) && Finite(p.y) && Finite(p.z);
        static bool Interior(Foot f, double horizontalLength) => f.T * horizontalLength > EpsilonMetres && (1 - f.T) * horizontalLength > EpsilonMetres;
        static int Segment(RoutePath route, float station)
        {
            int lo = 0, hi = route.Points.Length - 2;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (route.DistanceAtPoint(mid) <= station) lo = mid; else hi = mid - 1; }
            return lo;
        }
        static double BisectorValue(Vector3 p, Vector3 vertex, double ux, double uz, double vx, double vz)
            => (vz - uz) * (p.x - (double)vertex.x) + (ux - vx) * (p.z - (double)vertex.z);
        static Foot Project(RoutePath route, int i, Vector3 p)
        {
            Vector3 a = route.Points[i], b = route.Points[i + 1];
            double dx = b.x - (double)a.x, dz = b.z - (double)a.z;
            double den = dx * dx + dz * dz;
            if (den <= 1e-12) return new Foot { T = 0, Station = route.DistanceAtPoint(i), Separation = double.PositiveInfinity };
            double t = Math.Max(0, Math.Min(1, ((p.x - (double)a.x) * dx + (p.z - (double)a.z) * dz) / den));
            double ex = p.x - (double)a.x - t * dx, ez = p.z - (double)a.z - t * dz;
            return new Foot { T = t, Station = route.DistanceAtPoint(i) + t * (route.DistanceAtPoint(i + 1) - (double)route.DistanceAtPoint(i)), Separation = Math.Sqrt(ex * ex + ez * ez) };
        }
        static bool GloballyLocal(RoutePath route, Vector3 p, int i, int j, double selectedSeparation)
        {
            for (int s = 0; s < route.Points.Length - 1; s++)
            {
                double distance = Project(route, s, p).Separation;
                if (distance < selectedSeparation - EpsilonMetres) return false;
                if (s != i && s != j && distance <= selectedSeparation + EpsilonMetres) return false;
            }
            return true;
        }
    }
}
