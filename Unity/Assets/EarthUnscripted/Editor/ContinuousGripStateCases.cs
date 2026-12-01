using System;
using EarthUnscripted;

// Framework-free executable cases. Root can compile with ContinuousGripState.cs and run Main.
public static class ContinuousGripStateCases
{
    static void Check(bool condition, string message)
    { if (!condition) throw new Exception(message); }
    static ContinuousGripState.Sample Sample(double prior, string context = "asphalt")
    {
        return new ContinuousGripState.Sample { Dt = .02, ModelGripPrior = prior,
            GroundedWheels = 4, TrackingStable = true, SurfaceContext = context };
    }
    static void Excite(ref ContinuousGripState.Sample s, double g)
    { s.LongitudinalAcceleration = s.LongitudinalDemand = g * 9.81; }
    public static void Main()
    {
        var state = new ContinuousGripState();
        var s = Sample(1); state.Update(s);
        s.ModelGripPrior = .4; state.Update(s);
        Check(state.EffectiveGrip == .4 && state.LastResponse == "priorLoss", "wet loss must be immediate");
        s.ModelGripPrior = 1;
        for (int i = 0; i < 500; i++) state.Update(s);
        Check(state.EffectiveGrip == .4, "quiet straight must not infer recovered grip");
        for (int i = 0; i < 600; i++)
        {
            // A controller incrementally probes the envelope with stable measured traction.
            Excite(ref s, state.EffectiveGrip + .01); state.Update(s);
        }
        Check(state.EffectiveGrip > .69 && state.EffectiveGrip < .71,
            "controlled straight traction must recover at bounded .025 grip/second");
        double beforeAir = state.EffectiveGrip, confidence = state.Confidence;
        s.GroundedWheels = 0; s.ModelGripPrior = .1; s.SurfaceContext = "grass";
        s.CapabilityChanged = true; s.SetupGripScale = .5;
        state.Update(s);
        Check(state.EffectiveGrip == beforeAir && state.Confidence == confidence &&
            state.ExcludedAirSamples == 1 && state.ContextCount == 1 && state.SetupChanges == 0,
            "air must preserve envelope, context, setup and confidence");
        s = Sample(.2, "grass"); state.Update(s);
        Check(state.EffectiveGrip == .2, "grass must select separate low capability memory");
        s = Sample(1); state.Update(s);
        Check(state.EffectiveGrip == beforeAir, "asphalt memory must survive grass excursion");
        s.CapabilityChanged = true; s.SetupGripScale = 1.2; state.Update(s);
        Check(Math.Abs(state.EffectiveGrip - beforeAir * 1.2) < 1e-10 && state.ContextCount == 2,
            "tyre upgrade must rescale retained proven knowledge");
        s.SetupGripScale = 0; state.Update(s); // Engine-only change event.
        Check(Math.Abs(state.EffectiveGrip - beforeAir * 1.2) < 1e-10,
            "engine-only setup change must preserve grip knowledge");
        s.CapabilityChanged = false; s.TrackingStable = false;
        Excite(ref s, .2); s.RearSyntheticSlip = .5;
        double beforeSlip = state.EffectiveGrip; state.Update(s);
        Check(state.EffectiveGrip < beforeSlip && beforeSlip - state.EffectiveGrip <= .080001,
            "slip loss must be fast but bounded by dt");
        // No speed input: slow corner with real lateral excitation can also recover.
        var slow = new ContinuousGripState(); var c = Sample(.1); slow.Update(c);
        c.ModelGripPrior = .3; c.LateralAcceleration = c.LateralDemand = .11 * 9.81;
        for (int i = 0; i < 20; i++) slow.Update(c);
        Check(slow.EffectiveGrip > .1 && slow.EffectiveGrip <= .111,
            "slow-corner excitation must support cautious recovery");
        c.Dt = double.NaN; double beforeInvalid = slow.EffectiveGrip; slow.Update(c);
        Check(slow.EffectiveGrip == beforeInvalid && slow.InvalidSamples == 1, "invalid sample must be excluded");
        var icy=new ContinuousGripState();var low=Sample(.043,"loose/ice");icy.Update(low);
        Check(Math.Abs(icy.EffectiveGrip-.043)<1e-10,"compound ice/loose prior below.08 must never be inflated");
        Console.WriteLine("ContinuousGripState: all focused cases passed, including compound low grip");
    }
}
