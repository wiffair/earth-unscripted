using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Call only after the original large-progress-jump predicate fires.
    // Caller must retain every existing physical/track/checkpoint/distance guard.
    internal static class QaAdjacentProjectionSwitch
    {
        // 2 mm covers float stations/coordinates (~1e-4 m here), not route movement.
        const double EpsilonMetres = .002;
        struct Foot { public double T, Station, Separation; }

        public static bool TryQualify(RoutePath route, Vector3 previous, Vector3 current,
            float previousStation, float currentStation, float moved, bool physicalPoseValid,
            out JObject diagnostic)
        {
            diagnostic = new JObject { ["kind"] = "adjacent_inner_bisector", ["qualified"] = false };
            if (!physicalPoseValid) return Reject(diagnostic, "physical_pose_guard_failed");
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
            double halfWidth = Math.Min(route.Width(previousStation), route.Width(currentStation)) * .5;
            halfWidth = Math.Min(halfWidth, Math.Min(route.Width((float)fi.Station), route.Width((float)fj.Station)) * .5);
            if (double.IsNaN(halfWidth) || double.IsInfinity(halfWidth) || halfWidth <= 0 ||
                Math.Max(Math.Max(before.Separation, after.Separation), Math.Max(fi.Separation, fj.Separation)) > halfWidth)
                return Reject(diagnostic, "outside_existing_track_width");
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
