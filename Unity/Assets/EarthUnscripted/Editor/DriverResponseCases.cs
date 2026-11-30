using System;
using System.Collections.Generic;

namespace Earth33.DriverResponse
{
    /// <summary>Framework-free deterministic cases: call RunAll(), which throws on failure.</summary>
    public static class DriverResponseCases
    {
        public static string[] RunAll()
        {
            var passed = new List<string>();
            PersistenceCases(passed);
            var instructor = DriverResponseProfile.Create(.95, .95);
            var stig = DriverResponseProfile.Create(.90, .90);
            var original = DriverResponseProfile.Create(.50, .50);
            Require(instructor.PerceptionDelaySeconds < stig.PerceptionDelaySeconds && stig.PerceptionDelaySeconds < original.PerceptionDelaySeconds, "profile ordering");
            Require(Math.Abs(original.Learn(.2).NaturalAbility - .5) < 1e-12, "ability remains independent");
            var ideal = DriverResponseProfile.Create(1, 1);
            Require(ideal.IsIdealProfile && ideal.PerceptionDelaySeconds == 0 && ideal.ControlTimeConstant == 0 && ideal.Precision == 1, "ideal semantic endpoint");
            Require(!DriverResponseProfile.Create(1, .9).IsIdealProfile, "ideal requires both attributes");
            Require(DriverResponseProfile.Create(.97, .97).PerceptionDelaySeconds > .14
                && DriverResponseProfile.Create(.98, .98).PerceptionDelaySeconds > .14, "elite profiles retain human feedback delay");
            passed.Add("profile ordering, independent learning, elite human delay and ideal endpoint");
            double a = Exercise(.01, passed);
            double b = Exercise(.02, passed);
            Require(Math.Abs(a - b) < .006, "timestep consistency");
            passed.Add("10 ms / 20 ms timestep consistency");
            return passed.ToArray();
        }

        private static double Exercise(double dt, List<string> passed)
        {
            var observer = new RacingGripObserverV2();
            var input = Base(dt);
            var initial = observer.Update(input);
            input.Throttle = .8;
            input.RearSyntheticSlip = .9;
            input.DemandedLateralAccelerationMps2 = .65 * 9.81;
            input.MeasuredLateralAccelerationMps2 = .60 * 9.81;
            GripObserverSnapshot snapshot = initial;
            for (int i = 0; i < (int)Math.Round(.24 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == 1 && snapshot.LocalTractionDemandScale < 1 && snapshot.GlobalReductionCount == 0, "brief RWD slip stays local");
            input.GroundedWheels = new[] { false, false, false, false };
            input.DemandedLateralAccelerationMps2 = 9.81;
            input.MeasuredLateralAccelerationMps2 = 0;
            input.BodySideslipRadians = .3;
            for (int i = 0; i < (int)Math.Round(2 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == 1 && snapshot.GlobalReductionCount == 0, "air ignored");
            input.ModelGripPrior = .35;
            snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == .35 && snapshot.Reason == "ModelPriorCeilingLoss", "wet prior ceiling immediate even airborne");
            input.ModelGripPrior = 1;
            input.GroundedWheels = new[] { true, true, true, true };
            input.Throttle = 0;
            input.RearSyntheticSlip = 0;
            input.BodySideslipRadians = 0;
            input.DemandedLateralAccelerationMps2 = 0;
            input.MeasuredLateralAccelerationMps2 = 0;
            for (int i = 0; i < (int)Math.Round(5 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == .35, "quiet prior cannot inflate learned capability");
            input.SurfaceContext = "other-dry";
            snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == 1, "new surface initializes independently");
            input.SurfaceContext = "dry";
            snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == .35, "surface memory retained");
            input.SetupGripScale = .7;
            snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == .35 && Math.Abs(snapshot.EffectiveGrip - .245) < 1e-12, "setup scaling separate");
            input.SetupGripScale = 1;
            input.DemandedLateralAccelerationMps2 = .65 * 9.81;
            input.MeasuredLateralAccelerationMps2 = .60 * 9.81;
            for (int i = 0; i < (int)Math.Round(2 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip > .38 && snapshot.EstimatedGrip < .41, "cautious demonstrated recovery");
            input.SurfaceContext = "sustained-limit";
            input.DemandedLateralAccelerationMps2 = 9.81;
            input.MeasuredLateralAccelerationMps2 = .4 * 9.81;
            for (int i = 0; i < (int)Math.Round(3 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip < .8 && snapshot.EstimatedGrip >= .48 && snapshot.UndersteerSeconds > 2.9, "sustained directional evidence reduces capability");
            double sustainedResult = snapshot.EstimatedGrip;
            input.SurfaceContext = "oversteer";
            input.RearSyntheticSlip = .5;
            input.BodySideslipRadians = .15;
            for (int i = 0; i < (int)Math.Round(.5 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == 1 && snapshot.OversteerSeconds > .49 && snapshot.UndersteerSeconds == 0, "oversteer is separate transient evidence");
            for (int i = 0; i < (int)Math.Round(1.5 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip < 1 && snapshot.Reason == "SustainedOversteerEvidence", "sustained oversteer evidence");
            input.SurfaceContext = "invalid-signal";
            input.MeasuredLateralAccelerationMps2 = double.NaN;
            input.RearSyntheticSlip = 0;
            input.BodySideslipRadians = 0;
            for (int i = 0; i < (int)Math.Round(3 / dt); i++) snapshot = observer.Update(input);
            Require(snapshot.EstimatedGrip == 1 && snapshot.EvidenceSeconds == 0, "invalid signals cannot prove grip loss");
            passed.Add("dt=" + dt + ": slip, air, wet cap, quiet, contexts, setup, recovery, directional limits, invalid signals");
            return sustainedResult;
        }

        private static void PersistenceCases(List<string> passed)
        {
            var observer = new RacingGripObserverV2();
            var input = Base(.02);
            input.ModelGripPrior = .01;
            Require(observer.Update(input).EstimatedGrip == .01, "legitimate .01 prior respected");
            input.SurfaceContext = "second";
            input.ModelGripPrior = 1;
            input.DemandedLateralAccelerationMps2 = 9.81;
            input.MeasuredLateralAccelerationMps2 = .4 * 9.81;
            for (int i = 0; i < 50; i++) observer.Update(input);
            GripObserverState saved = observer.ExportState();
            var restored = new RacingGripObserverV2();
            restored.RestoreState(saved);
            Require(StateEqual(saved, restored.ExportState()), "all context state roundtrips");
            // A caller may edit its exported DTO without touching the live observer.
            saved.Contexts[0].EstimatedGrip = .7;
            Require(observer.ExportState().Contexts[0].EstimatedGrip == .01, "export deep copy");
            string error;
            for (int invalid = 0; invalid < 8; invalid++)
            {
                GripObserverState bad = observer.ExportState();
                if (invalid == 0) bad.SchemaVersion = 99;
                if (invalid == 1) bad.Contexts[1].EstimatedGrip = double.NaN;
                if (invalid == 2) bad.Contexts[1].Confidence = 1.01;
                if (invalid == 3) bad.Contexts[1].UndersteerSeconds = -1;
                if (invalid == 4) bad.Contexts[1].GlobalReductionCount = -1;
                if (invalid == 5) bad.LastContext = "missing";
                if (invalid == 6) bad.Contexts.Add(bad.Contexts[0]);
                if (invalid == 7) bad.Contexts = null;
                GripObserverState before = observer.ExportState();
                Require(!observer.RestoreState(bad, out error) && !string.IsNullOrEmpty(error), "invalid state refused");
                Require(StateEqual(before, observer.ExportState()), "invalid restore is atomic");
            }
            Require(SameProperties(observer.Update(input), restored.Update(input)), "next update exactly equal after restore/refusal");
            input.SurfaceContext = "dry";
            input.DemandedLateralAccelerationMps2 = 0;
            input.MeasuredLateralAccelerationMps2 = 0;
            Require(SameProperties(observer.Update(input), restored.Update(input)), "inactive context continuation exactly equal");
            var empty = new RacingGripObserverV2();
            empty.RestoreState(new RacingGripObserverV2().ExportState());
            Require(empty.ExportState().Contexts.Count == 0, "empty observer roundtrip");
            passed.Add("persistence: full roundtrip, exact continuation, deep copy, atomic invalid refusal, .01 prior");
        }

        private static bool StateEqual(GripObserverState left, GripObserverState right)
        {
            if (left.SchemaVersion != right.SchemaVersion || left.LastContext != right.LastContext || left.Contexts.Count != right.Contexts.Count) return false;
            for (int i = 0; i < left.Contexts.Count; i++)
                if (!SameProperties(left.Contexts[i], right.Contexts[i])) return false;
            return true;
        }

        private static bool SameProperties<T>(T left, T right)
        {
            foreach (var property in typeof(T).GetProperties())
                if (!object.Equals(property.GetValue(left, null), property.GetValue(right, null))) return false;
            return true;
        }

        private static GripObservation Base(double dt)
        {
            return new GripObservation {
                DeltaTimeSeconds = dt, ModelGripPrior = 1, SurfaceContext = "dry",
                GroundedWheels = new[] { true, true, true, true }, SetupGripScale = 1
            };
        }
        private static void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("DriverResponseCases failed: " + name);
        }
    }
}
