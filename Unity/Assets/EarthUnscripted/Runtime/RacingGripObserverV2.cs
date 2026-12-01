using System;
using System.Collections.Generic;

namespace Earth33.DriverResponse
{
    public sealed class GripObservation
    {
        public double DeltaTimeSeconds { get; set; }
        public double ModelGripPrior { get; set; }
        public string SurfaceContext { get; set; } = "default";
        public double SetupGripScale { get; set; } = 1;
        public bool[] GroundedWheels { get; set; }
        public double RearSyntheticSlip { get; set; }
        public double BodySideslipRadians { get; set; }
        public double MeasuredLateralAccelerationMps2 { get; set; }
        public double MeasuredLongitudinalAccelerationMps2 { get; set; }
        public double DemandedLateralAccelerationMps2 { get; set; }
        public double DemandedLongitudinalAccelerationMps2 { get; set; }
        public double Throttle { get; set; }
        public double Brake { get; set; }
    }

    public sealed class GripObserverSnapshot
    {
        public string SurfaceContext { get; set; }
        public double EstimatedGrip { get; set; }
        public double EffectiveGrip { get; set; }
        public double ModelGripPrior { get; set; }
        public double SetupGripScale { get; set; }
        public double LocalTractionDemandScale { get; set; }
        public double Confidence { get; set; }
        public string Reason { get; set; }
        public int GroundedWheelCount { get; set; }
        public double EvidenceSeconds { get; set; }
        public double RecoverySeconds { get; set; }
        public double UndersteerSeconds { get; set; }
        public double OversteerSeconds { get; set; }
        public int BriefRearSlipFrames { get; set; }
        public int AirborneFrames { get; set; }
        public int GlobalReductionCount { get; set; }
    }

    /// <summary>Versioned complete persistence DTO. Export owns all nested objects.</summary>
    public sealed class GripObserverState
    {
        public int SchemaVersion { get; set; }
        public string LastContext { get; set; }
        public List<GripObserverContextState> Contexts { get; set; }
    }

    public sealed class GripObserverContextState
    {
        public string SurfaceContext { get; set; }
        public double EstimatedGrip { get; set; }
        public double Confidence { get; set; }
        public double UndersteerSeconds { get; set; }
        public double OversteerSeconds { get; set; }
        public double RecoverySeconds { get; set; }
        public int BriefRearSlipFrames { get; set; }
        public int AirborneFrames { get; set; }
        public int GlobalReductionCount { get; set; }
    }

    /// <summary>
    /// Conservative surface-capability memory. Rear wheelspin is a local traction warning;
    /// it is never sufficient evidence on its own to reduce lateral surface capability.
    /// Demand must describe requested acceleration, not steering angle or force in newtons.
    /// </summary>
    public sealed class RacingGripObserverV2
    {
        private sealed class ContextState
        {
            public double Grip, Understeer, Oversteer, Recovery, Confidence;
            public int BriefRearSlipFrames, AirborneFrames, Reductions;
        }
        private Dictionary<string, ContextState> contexts = new Dictionary<string, ContextState>();
        private string lastContext;
        private const double G = 9.81;
        private const double MaximumEvidenceSeconds = 86400;

        public GripObserverState ExportState()
        {
            var result = new GripObserverState {
                SchemaVersion = 1, LastContext = lastContext,
                Contexts = new List<GripObserverContextState>()
            };
            var keys = new List<string>(contexts.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                ContextState state = contexts[key];
                result.Contexts.Add(new GripObserverContextState {
                    SurfaceContext = key, EstimatedGrip = state.Grip, Confidence = state.Confidence,
                    UndersteerSeconds = state.Understeer, OversteerSeconds = state.Oversteer,
                    RecoverySeconds = state.Recovery, BriefRearSlipFrames = state.BriefRearSlipFrames,
                    AirborneFrames = state.AirborneFrames, GlobalReductionCount = state.Reductions
                });
            }
            return result;
        }

        public void RestoreState(GripObserverState saved)
        {
            string error;
            if (!RestoreState(saved, out error)) throw new ArgumentException(error, "saved");
        }

        /// <summary>Refuses an invalid save without changing any live state.</summary>
        public bool RestoreState(GripObserverState saved, out string error)
        {
            error = null;
            if (saved == null || saved.SchemaVersion != 1 || saved.Contexts == null)
            { error = "Missing state/contexts or unsupported schema version (expected 1)."; return false; }
            var replacement = new Dictionary<string, ContextState>(StringComparer.Ordinal);
            foreach (GripObserverContextState item in saved.Contexts)
            {
                if (item == null || string.IsNullOrEmpty(item.SurfaceContext) || replacement.ContainsKey(item.SurfaceContext))
                { error = "Context records must be non-null with unique, nonempty surface keys."; return false; }
                if (!InRange(item.EstimatedGrip, .0001, 3) || !InRange(item.Confidence, 0, 1)
                    || !InRange(item.UndersteerSeconds, 0, MaximumEvidenceSeconds)
                    || !InRange(item.OversteerSeconds, 0, MaximumEvidenceSeconds)
                    || !InRange(item.RecoverySeconds, 0, MaximumEvidenceSeconds)
                    || item.BriefRearSlipFrames < 0 || item.AirborneFrames < 0 || item.GlobalReductionCount < 0)
                { error = "Context contains non-finite or out-of-range capability, confidence, evidence or counters."; return false; }
                replacement.Add(item.SurfaceContext, new ContextState {
                    Grip = item.EstimatedGrip, Confidence = item.Confidence,
                    Understeer = item.UndersteerSeconds, Oversteer = item.OversteerSeconds,
                    Recovery = item.RecoverySeconds, BriefRearSlipFrames = item.BriefRearSlipFrames,
                    AirborneFrames = item.AirborneFrames, Reductions = item.GlobalReductionCount
                });
            }
            if ((replacement.Count == 0 && saved.LastContext != null)
                || (replacement.Count > 0 && (saved.LastContext == null || !replacement.ContainsKey(saved.LastContext))))
            { error = "LastContext must identify a retained context, or be null for empty state."; return false; }
            // Commit only after every record and the cross-record reference have passed validation.
            contexts = replacement;
            lastContext = saved.LastContext;
            return true;
        }

        private static bool InRange(double x, double low, double high) { return IsFinite(x) && x >= low && x <= high; }
        private static int Increment(int value) { return value == int.MaxValue ? value : value + 1; }


        public GripObserverSnapshot Update(GripObservation input)
        {
            if (input == null) throw new ArgumentNullException("input");
            string context = string.IsNullOrEmpty(input.SurfaceContext) ? "default" : input.SurfaceContext;
            double prior = Clamp(Finite(input.ModelGripPrior, 1), .0001, 3);
            double setup = Clamp(Finite(input.SetupGripScale, 1), .1, 3);
            ContextState state;
            if (!contexts.TryGetValue(context, out state))
            {
                state = new ContextState { Grip = prior, Confidence = .2 };
                contexts.Add(context, state);
            }
            if (lastContext != context)
            {
                state.Understeer = 0; state.Oversteer = 0; state.Recovery = 0;
                lastContext = context;
            }
            string reason = "NoInformativeExcitation";
            if (state.Grip > prior) { state.Grip = prior; reason = "ModelPriorCeilingLoss"; }
            double dt = Clamp(Finite(input.DeltaTimeSeconds, 0), 0, .25);
            int grounded = 0;
            if (input.GroundedWheels != null)
                for (int i = 0; i < Math.Min(4, input.GroundedWheels.Length); i++)
                    if (input.GroundedWheels[i]) grounded++;
            double slip = Math.Abs(Finite(input.RearSyntheticSlip, 0));
            double sideslip = Math.Abs(Finite(input.BodySideslipRadians, 0));
            double localTraction = grounded >= 3 && input.Throttle > .1 && slip > .1
                ? Clamp(1 / (1 + 2 * (slip - .1)), .25, 1) : 1;
            // Accelerations divided by setup scale estimate surface coefficient, independently of setup.
            double lat = Math.Abs(Finite(input.MeasuredLateralAccelerationMps2, 0)) / (G * setup);
            double lon = Math.Abs(Finite(input.MeasuredLongitudinalAccelerationMps2, 0)) / (G * setup);
            double demandLat = Math.Abs(Finite(input.DemandedLateralAccelerationMps2, 0)) / (G * setup);
            double demandLon = Math.Abs(Finite(input.DemandedLongitudinalAccelerationMps2, 0)) / (G * setup);
            double measured = Math.Sqrt(lat * lat + lon * lon);
            double demanded = Math.Sqrt(demandLat * demandLat + demandLon * demandLon);
            bool validSignals = IsFinite(input.MeasuredLateralAccelerationMps2) && IsFinite(input.MeasuredLongitudinalAccelerationMps2)
                && IsFinite(input.DemandedLateralAccelerationMps2) && IsFinite(input.DemandedLongitudinalAccelerationMps2)
                && IsFinite(input.RearSyntheticSlip) && IsFinite(input.BodySideslipRadians);
            bool informative = validSignals && grounded == 4 && demandLat > .30 && demanded > .70 * state.Grip;
            bool oversteer = informative && slip > .15 && sideslip > .08 && lat < demandLat * .8;
            bool understeer = informative && slip < .10 && sideslip < .08 && lat < demandLat * .65;
            if (dt > 0)
            {
                state.Understeer = understeer ? Math.Min(MaximumEvidenceSeconds, state.Understeer + dt) : Math.Max(0, state.Understeer - 2 * dt);
                state.Oversteer = oversteer ? Math.Min(MaximumEvidenceSeconds, state.Oversteer + dt) : Math.Max(0, state.Oversteer - 2 * dt);
                if (grounded < 4)
                {
                    state.AirborneFrames = Increment(state.AirborneFrames);
                    if (reason != "ModelPriorCeilingLoss") reason = "AirborneOrPartialContactIgnored";
                }
                else if (slip > .1 && !oversteer)
                {
                    state.BriefRearSlipFrames = Increment(state.BriefRearSlipFrames);
                    if (reason != "ModelPriorCeilingLoss") reason = "LocalRearTractionTransient";
                }
                // Different directional histories cannot combine to cross the persistence threshold.
                if ((understeer && state.Understeer > .75 + 1e-9) || (oversteer && state.Oversteer > .90 + 1e-9))
                {
                    double target = Math.Min(state.Grip, Math.Max(.12, measured + .08));
                    double previous = state.Grip;
                    state.Grip += (target - state.Grip) * (1 - Math.Exp(-dt / 1.2));
                    if (state.Grip < previous - 1e-9) state.Reductions = Increment(state.Reductions);
                    state.Confidence = Math.Min(.9, state.Confidence + dt * .15);
                    if (reason != "ModelPriorCeilingLoss") reason = understeer ? "SustainedUndersteerEvidence" : "SustainedOversteerEvidence";
                }
                // Raising a stored estimate requires demonstrated acceleration, never a quiet prior.
                bool recovery = validSignals && grounded == 4 && measured > state.Grip * 1.05 && demanded > .25 && sideslip < .08 && slip < .1;
                state.Recovery = recovery ? Math.Min(MaximumEvidenceSeconds, state.Recovery + dt) : Math.Max(0, state.Recovery - 2 * dt);
                if (recovery && state.Recovery > .40 + 1e-9)
                {
                    double target = Math.Min(prior, measured * .98);
                    if (target > state.Grip)
                    {
                        state.Grip = Math.Min(target, state.Grip + .03 * dt);
                        state.Confidence = Math.Min(.9, state.Confidence + dt * .1);
                        if (reason != "ModelPriorCeilingLoss") reason = "DemonstratedAccelerationRecovery";
                    }
                }
            }
            return new GripObserverSnapshot {
                SurfaceContext = context, EstimatedGrip = state.Grip, EffectiveGrip = state.Grip * setup,
                ModelGripPrior = prior, SetupGripScale = setup, LocalTractionDemandScale = localTraction,
                Confidence = state.Confidence, Reason = reason, GroundedWheelCount = grounded,
                EvidenceSeconds = Math.Max(state.Understeer, state.Oversteer), RecoverySeconds = state.Recovery,
                UndersteerSeconds = state.Understeer, OversteerSeconds = state.Oversteer,
                BriefRearSlipFrames = state.BriefRearSlipFrames, AirborneFrames = state.AirborneFrames,
                GlobalReductionCount = state.Reductions
            };
        }
        private static bool IsFinite(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        private static double Finite(double x, double fallback) { return double.IsNaN(x) || double.IsInfinity(x) ? fallback : x; }
        private static double Clamp(double x, double low, double high) { return Math.Max(low, Math.Min(high, x)); }
    }
}
