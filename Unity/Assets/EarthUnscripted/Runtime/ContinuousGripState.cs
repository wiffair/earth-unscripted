using System;
using System.Collections.Generic;

namespace EarthUnscripted
{
    // Empirical acceleration envelope, not a tyre-force sensor. Units: m/s², radians, seconds.
    // The owner persists this instance across laps/setup changes; track memory lives elsewhere.
    public sealed class ContinuousGripState
    {
        public struct Sample
        {
            public double Dt, ModelGripPrior;
            public double LateralAcceleration, LongitudinalAcceleration;
            public double LateralDemand, LongitudinalDemand;
            public double RearSyntheticSlip, SideslipRadians;
            public bool TrackingStable, CapabilityChanged;
            public int GroundedWheels;
            public string SurfaceContext;
            // Explicit new/old fitted tyre capability ratio, NOT wet/dry current Grip ratio.
            // Zero/unset means retain knowledge unchanged (engine/brake/etc. upgrades).
            public double SetupGripScale;
        }
        sealed class Memory
        {
            public double Estimate, Confidence;
        }
        readonly Dictionary<string, Memory> memories = new Dictionary<string, Memory>();
        Memory active;
        string context;
        public double EffectiveGrip { get; private set; }
        public double Confidence { get { return active == null ? 0 : active.Confidence; } }
        public double ObservedAccelerationG { get; private set; }
        public double RequestedAccelerationG { get; private set; }
        public string Context { get { return context; } }
        public string LastResponse { get; private set; }
        public int ContextChanges { get; private set; }
        public int SetupChanges { get; private set; }
        public int LossResponses { get; private set; }
        public int RecoverySamples { get; private set; }
        public int ExcludedAirSamples { get; private set; }
        public int InvalidSamples { get; private set; }
        public int ContextCount { get { return memories.Count; } }
        public bool LastSampleExcited { get; private set; }
        const double G = 9.81, MinGrip = .01, MaxGrip = 3;
        static double Clamp(double v, double a, double b) { return Math.Max(a, Math.Min(b, v)); }
        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        // Versioned, complete empirical memory. Load through a temporary instance so failure
        // cannot partially replace an in-use controller. Save/load are outside the frame loop.
        public Newtonsoft.Json.Linq.JObject ExportCheckpoint()
        {
            var contexts = new Newtonsoft.Json.Linq.JObject();
            var keys = new List<string>(memories.Keys); keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
                contexts[key] = new Newtonsoft.Json.Linq.JObject { ["estimate"] = memories[key].Estimate, ["confidence"] = memories[key].Confidence };
            return new Newtonsoft.Json.Linq.JObject {
                ["schemaVersion"] = 1, ["contexts"] = contexts, ["context"] = context,
                ["effectiveGrip"] = EffectiveGrip, ["observedAccelerationG"] = ObservedAccelerationG,
                ["requestedAccelerationG"] = RequestedAccelerationG, ["lastResponse"] = LastResponse,
                ["contextChanges"] = ContextChanges, ["setupChanges"] = SetupChanges,
                ["lossResponses"] = LossResponses, ["recoverySamples"] = RecoverySamples,
                ["excludedAirSamples"] = ExcludedAirSamples, ["invalidSamples"] = InvalidSamples,
                ["lastSampleExcited"] = LastSampleExcited };
        }
        static double CheckNumber(Newtonsoft.Json.Linq.JObject o, string key, double min, double max)
        {
            var t = o[key];
            if (t == null || (t.Type != Newtonsoft.Json.Linq.JTokenType.Float && t.Type != Newtonsoft.Json.Linq.JTokenType.Integer))
                throw new ArgumentException("Invalid grip checkpoint number: " + key);
            double v = (double)t;
            if (!Finite(v) || v < min || v > max) throw new ArgumentException("Out-of-range grip checkpoint: " + key);
            return v;
        }
        static int CheckCount(Newtonsoft.Json.Linq.JObject o, string key)
        {
            double n = CheckNumber(o, key, 0, int.MaxValue);
            if (Math.Truncate(n) != n) throw new ArgumentException("Invalid grip counter: " + key);
            return (int)n;
        }
        public void RestoreCheckpoint(Newtonsoft.Json.Linq.JObject saved)
        {
            if (saved == null || (int?)saved["schemaVersion"] != 1) throw new ArgumentException("Unsupported grip checkpoint schema");
            var restored = new ContinuousGripState();
            var contexts = saved["contexts"] as Newtonsoft.Json.Linq.JObject;
            if (contexts == null || contexts.Count > 128) throw new ArgumentException("Invalid grip contexts");
            foreach (var p in contexts.Properties())
            {
                if (string.IsNullOrEmpty(p.Name) || p.Name.Length > 256 || !(p.Value is Newtonsoft.Json.Linq.JObject)) throw new ArgumentException("Invalid grip context");
                var m = (Newtonsoft.Json.Linq.JObject)p.Value;
                restored.memories.Add(p.Name, new Memory { Estimate = CheckNumber(m,"estimate",MinGrip,MaxGrip), Confidence = CheckNumber(m,"confidence",0,1) });
            }
            var contextToken = saved["context"];
            if (contextToken == null || (contextToken.Type != Newtonsoft.Json.Linq.JTokenType.Null && contextToken.Type != Newtonsoft.Json.Linq.JTokenType.String)) throw new ArgumentException("Invalid active grip context");
            restored.context = (string)contextToken;
            if (restored.context != null && !restored.memories.TryGetValue(restored.context, out restored.active)) throw new ArgumentException("Missing active grip context");
            restored.EffectiveGrip = CheckNumber(saved,"effectiveGrip",0,MaxGrip);
            restored.ObservedAccelerationG = CheckNumber(saved,"observedAccelerationG",0,1e8);
            restored.RequestedAccelerationG = CheckNumber(saved,"requestedAccelerationG",0,1e8);
            var response = saved["lastResponse"];
            if (response == null || (response.Type != Newtonsoft.Json.Linq.JTokenType.Null && response.Type != Newtonsoft.Json.Linq.JTokenType.String)) throw new ArgumentException("Invalid grip response");
            restored.LastResponse = (string)response;
            restored.ContextChanges=CheckCount(saved,"contextChanges"); restored.SetupChanges=CheckCount(saved,"setupChanges");
            restored.LossResponses=CheckCount(saved,"lossResponses"); restored.RecoverySamples=CheckCount(saved,"recoverySamples");
            restored.ExcludedAirSamples=CheckCount(saved,"excludedAirSamples"); restored.InvalidSamples=CheckCount(saved,"invalidSamples");
            if (saved["lastSampleExcited"] == null || saved["lastSampleExcited"].Type != Newtonsoft.Json.Linq.JTokenType.Boolean) throw new ArgumentException("Invalid grip sample state");
            restored.LastSampleExcited=(bool)saved["lastSampleExcited"];
            memories.Clear(); foreach(var p in restored.memories) memories.Add(p.Key,p.Value);
            context=restored.context; active=restored.active; EffectiveGrip=restored.EffectiveGrip;
            ObservedAccelerationG=restored.ObservedAccelerationG; RequestedAccelerationG=restored.RequestedAccelerationG;
            LastResponse=restored.LastResponse; ContextChanges=restored.ContextChanges; SetupChanges=restored.SetupChanges;
            LossResponses=restored.LossResponses; RecoverySamples=restored.RecoverySamples;
            ExcludedAirSamples=restored.ExcludedAirSamples; InvalidSamples=restored.InvalidSamples; LastSampleExcited=restored.LastSampleExcited;
        }
        // Legacy reports never exported context confidence/history. This is deliberately a seed.
        public void SeedLegacy(double estimate, double confidence, string surfaceContext)
        {
            if (!Finite(estimate) || estimate < MinGrip || estimate > MaxGrip || !Finite(confidence) || confidence < 0 || confidence > 1 || string.IsNullOrEmpty(surfaceContext)) throw new ArgumentException("Invalid legacy grip seed");
            memories.Clear(); active=new Memory { Estimate=estimate, Confidence=confidence }; context=surfaceContext;
            memories.Add(context,active); EffectiveGrip=estimate;
        }

        public double Update(Sample s)
        {
            LastSampleExcited = false;
            // Air samples cannot change memories, context, setup scale, confidence or envelope.
            // Caller must keep CapabilityChanged pending until a grounded sample is accepted.
            if (s.GroundedWheels < 2)
            {
                ExcludedAirSamples++; LastResponse = "airExcluded"; return EffectiveGrip;
            }
            if (!Finite(s.Dt) || s.Dt <= 0 || !Finite(s.ModelGripPrior) || s.ModelGripPrior <= 0 ||
                !Finite(s.LateralAcceleration) || !Finite(s.LongitudinalAcceleration) ||
                !Finite(s.LateralDemand) || !Finite(s.LongitudinalDemand) ||
                !Finite(s.RearSyntheticSlip) || !Finite(s.SideslipRadians))
            {
                InvalidSamples++; LastResponse = "invalidExcluded"; return EffectiveGrip;
            }
            double dt = Math.Min(s.Dt, .1), prior = Clamp(s.ModelGripPrior, MinGrip, MaxGrip);
            LastResponse = "held";
            if (s.CapabilityChanged)
            {
                double scale = Finite(s.SetupGripScale) && s.SetupGripScale > 0 ? Clamp(s.SetupGripScale, .25, 4) : 1;
                foreach (Memory m in memories.Values)
                {
                    m.Estimate = Clamp(m.Estimate * scale, MinGrip, MaxGrip);
                    m.Confidence *= .85;
                }
                SetupChanges++; LastResponse = "setupAdapted";
            }
            string key = string.IsNullOrEmpty(s.SurfaceContext) ? "unknown" : s.SurfaceContext;
            if (active == null || key != context)
            {
                if (!memories.TryGetValue(key, out active))
                {
                    active = new Memory { Estimate = prior, Confidence = .15 };
                    memories.Add(key, active);
                }
                context = key; ContextChanges++; LastResponse = "contextSelected";
            }
            ObservedAccelerationG = Math.Sqrt(s.LateralAcceleration * s.LateralAcceleration +
                s.LongitudinalAcceleration * s.LongitudinalAcceleration) / G;
            RequestedAccelerationG = Math.Sqrt(s.LateralDemand * s.LateralDemand +
                s.LongitudinalDemand * s.LongitudinalDemand) / G;
            // Current model prior is an immediate conservative ceiling; a rising prior is not evidence.
            if (prior < active.Estimate)
            {
                active.Estimate = prior; active.Confidence *= .75;
                LossResponses++; LastResponse = "priorLoss";
            }
            bool slipping = Math.Abs(s.RearSyntheticSlip) > .22 || Math.Abs(s.SideslipRadians) > .14;
            LastSampleExcited = RequestedAccelerationG >= .08 && ObservedAccelerationG >= .06;
            if (slipping && LastSampleExcited)
            {
                double target = Clamp(ObservedAccelerationG * .88, MinGrip, prior);
                if (target < active.Estimate)
                {
                    // Fast bounded response independent of frame count; model losses above are immediate.
                    active.Estimate = Math.Max(target, active.Estimate - 4 * dt);
                    active.Confidence = Math.Max(.05, active.Confidence - dt);
                    LossResponses++; LastResponse = "slipLoss";
                }
            }
            else if (!slipping && s.TrackingStable && LastSampleExcited)
            {
                // Only demonstrated acceleration supports growth. Small headroom permits cautious
                // probing near the existing envelope, including low-speed corners/straight traction.
                double demonstrated = Math.Min(ObservedAccelerationG, RequestedAccelerationG);
                double target = Math.Min(prior, demonstrated + .025);
                if (demonstrated >= active.Estimate * .90 && target > active.Estimate)
                {
                    active.Estimate = Math.Min(target, active.Estimate + .025 * dt);
                    RecoverySamples++; LastResponse = "excitedRecovery";
                }
                active.Confidence = Math.Min(.98, active.Confidence + .025 * dt);
            }
            EffectiveGrip = Clamp(active.Estimate, MinGrip, prior);
            return EffectiveGrip;
        }
    }
}
