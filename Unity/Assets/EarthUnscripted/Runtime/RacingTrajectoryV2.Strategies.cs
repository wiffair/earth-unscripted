using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Exploration;

namespace EarthUnscripted
{
    public sealed partial class RacingTrajectoryV2
    {
        List<CircuitCornerStrategy> strategyEntries;

        // Rebuild only at a lap boundary. Offsets refer to the unchanged source corridor,
        // in metres, positive to its right. Each window joins the reference with zero slope.
        // Admission checks the complete body and every intervening segment, as for the
        // original trajectory. Refusal keeps the original path; it never clips a point.
        internal static RacingTrajectoryV2 WithStrategies(RoutePath route, RacingTrajectoryV2 reference,
            IList<CircuitCornerStrategy> strategies, Options options, out string refusal)
        {
            int count = reference.Points.Length;
            var points = new Vector3[count];
            var offsets = (float[])reference.Offsets.Clone();
            for (int index = 0; index < count; index++)
            {
                float source = reference.SourceStations[index];
                float available = DrivingCorridorAllowance.CentreLimit(route,source,options);
                float learnedReserve=0;
                foreach (var strategy in strategies)
                {
                    learnedReserve=Mathf.Max(learnedReserve,FredCornerReward.MarginAt(strategy.TrackLimitCorrections,source));
                    if (source < strategy.Start || source > (strategy.Choice.ObservedStations!=null?strategy.End:strategy.MergeEnd)) continue;
                    if(strategy.Choice.ObservedStations!=null)
                    {
                        float observed=strategy.ObservedOffsetAt(source);
                        float fade=Mathf.Min(Mathf.SmoothStep(0,1,(source-strategy.Start)/30),Mathf.SmoothStep(0,1,(strategy.End-source)/30));
                        offsets[index]=Mathf.Lerp(offsets[index],observed,fade);
                    }
                    // A fraction of remaining usable width, not of the rendered kerb.
                    float shape = strategy.OffsetFractionAt(source);
                    float target = Math.Sign(shape) * available;
                    offsets[index] = Mathf.Lerp(offsets[index], target, Mathf.Abs(shape));
                }
                offsets[index]=Mathf.MoveTowards(offsets[index],0,learnedReserve);
                var right = Vector3.Cross(Vector3.up, route.PlanarForward(source)).normalized;
                points[index] = route.At(source) + right * offsets[index];
            }
            var result = new RacingTrajectoryV2(points, (float[])reference.SourceStations.Clone(), offsets);
            if (!Admit(route, result, options, out refusal)) return null;
            result.strategyEntries = new List<CircuitCornerStrategy>(strategies);
            result.Measure(options);
            result.Proof = (JObject)reference.Proof.DeepClone();
            result.Proof["strategyRecipe"] = CircuitLineLearner.Recipe;
            result.Proof["lengthMetres"] = result.Length;
            result.Proof["estimatedSeconds"] = result.EstimatedSeconds;
            result.Proof["strategyCount"] = strategies.Count;
            result.Proof["admitted"] = true;
            return result;
        }

        // Apply before the existing forward/backward force-limited envelope propagation.
        // An entry-speed trial changes requested speed, never grip or physical forces.
        void ApplyStrategyEntryTargets()
        {
            if (strategyEntries == null) return;
            for (int index = 0; index < SpeedLimits.Length; index++)
                foreach (var strategy in strategyEntries)
                    {
                        SpeedLimits[index] *= strategy.EntryScaleAt(SourceStations[index]);
                        if(strategy.Choice.ObservedEntrySpeedMps>0)
                        {
                            float distance=Mathf.Abs(SourceStations[index]-strategy.TurnIn);
                            float blend=Mathf.SmoothStep(0,1,1-distance/20);
                            SpeedLimits[index]=Mathf.Lerp(SpeedLimits[index],strategy.Choice.ObservedEntrySpeedMps,blend);
                        }
                    }
        }
    }

    // Persisted parameters are dimensionless usable-width fractions, metres of apex
    // displacement, and an entry speed ratio. Zero offsets reproduce the reference line.
    internal sealed class CircuitLineChoice
    {
        public float EntryWidth, ApexInside, ExitWidth, ApexShiftMetres, EntrySpeed = 1;
        public float[] ObservedStations,ObservedOffsets;
        public float ObservedEntrySpeedMps;
        public CircuitLineChoice Copy(){var result=(CircuitLineChoice)MemberwiseClone();result.ObservedStations=ObservedStations==null?null:(float[])ObservedStations.Clone();result.ObservedOffsets=ObservedOffsets==null?null:(float[])ObservedOffsets.Clone();return result;}
        public JObject Export() => JObject.FromObject(this);
        public static CircuitLineChoice Read(JToken token)
        {
            var value = token?.ToObject<CircuitLineChoice>() ?? throw new ArgumentException("Missing line choice");
            foreach (float number in new[] { value.EntryWidth, value.ApexInside, value.ExitWidth, value.ApexShiftMetres, value.EntrySpeed })
                if (float.IsNaN(number) || float.IsInfinity(number)) throw new ArgumentException("Nonfinite line choice");
            if (value.EntryWidth < 0 || value.EntryWidth > .8f || value.ApexInside < 0 || value.ApexInside > .8f ||
                value.ExitWidth < 0 || value.ExitWidth > .8f || Math.Abs(value.ApexShiftMetres) > 20 ||
                value.EntrySpeed < .88f || value.EntrySpeed > 1.02f) throw new ArgumentException("Unbounded line choice");
            if(float.IsNaN(value.ObservedEntrySpeedMps)||float.IsInfinity(value.ObservedEntrySpeedMps)||value.ObservedEntrySpeedMps<0||value.ObservedEntrySpeedMps>100)throw new ArgumentException("Invalid observed entry speed");
            if(value.ObservedStations!=null||value.ObservedOffsets!=null)
            {
                if(value.ObservedStations==null||value.ObservedOffsets==null||value.ObservedStations.Length!=value.ObservedOffsets.Length||value.ObservedStations.Length<3||value.ObservedStations.Length>256)throw new ArgumentException("Invalid observed line samples");
                for(int sample=0;sample<value.ObservedStations.Length;sample++)if(float.IsNaN(value.ObservedStations[sample])||float.IsInfinity(value.ObservedStations[sample])||float.IsNaN(value.ObservedOffsets[sample])||float.IsInfinity(value.ObservedOffsets[sample])||Math.Abs(value.ObservedOffsets[sample])>10||value.ObservedStations[sample]<0||sample>0&&value.ObservedStations[sample]<=value.ObservedStations[sample-1])throw new ArgumentException("Unordered/nonfinite observed line");
            }
            return value;
        }
    }

    internal sealed class CircuitCornerStrategy
    {
        public CornerFeature Corner;
        public CircuitLineChoice Choice;
        public JArray TrackLimitCorrections;
        public float Start, End, MergeEnd;
        public float TurnIn => (float)Corner.SourceTurnIn;
        public float Apex => Mathf.Clamp((float)Corner.SourceApex + Choice.ApexShiftMetres, TurnIn + 4, Exit - 4);
        public float Exit => (float)Corner.SourceExit;
        public float OffsetFractionAt(float source)
        {
            float sign = Math.Sign(Corner.PeakCurvature);
            float[] stations = { Start, TurnIn, Apex, Exit, MergeEnd };
            float[] fractions = { 0, -sign * Choice.EntryWidth, sign * Choice.ApexInside, -sign * Choice.ExitWidth, 0 };
            for (int knot = 1; knot < stations.Length; knot++)
                if (source <= stations[knot])
                    return Mathf.Lerp(fractions[knot - 1], fractions[knot], Mathf.SmoothStep(0, 1,
                        Mathf.InverseLerp(stations[knot - 1], stations[knot], source)));
            return 0;
        }
        public float ObservedOffsetAt(float source)
        {
            var stations=Choice.ObservedStations;var offsets=Choice.ObservedOffsets;
            if(source<=stations[0])return offsets[0];
            for(int index=1;index<stations.Length;index++)if(source<=stations[index])return Mathf.Lerp(offsets[index-1],offsets[index],Mathf.InverseLerp(stations[index-1],stations[index],source));
            return offsets[offsets.Length-1];
        }
        public float EntryScaleAt(float source)
        {
            // The entry-speed trade-off ends at the apex: the exit may accelerate
            // as soon as the ordinary tyre-force reserve allows, even before apex.
            if (source < TurnIn - 40 || source > Apex) return 1;
            float weight = source < TurnIn ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(TurnIn - 40, TurnIn, source)) :
                1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(TurnIn, Apex, source));
            return Mathf.Lerp(1, Choice.EntrySpeed, weight);
        }
    }
}
