using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class FredFeelContracts
    {
        static int checks;
        static void Need(bool condition, string reason)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("Fred feel: " + reason);
        }

        public static void Run()
        {
            float formulaDelay = FredSteeringFeel.FeelDelaySeconds(725, 160000, .9f, .9f);
            float roadDelay = FredSteeringFeel.FeelDelaySeconds(1350, 38000, .9f, .9f);
            Need(formulaDelay < roadDelay && formulaDelay > 0 && roadDelay < .05f,
                "Direct single-seater feel must precede soft road-car feel and visual planning");
            var observer = new FredSteeringLoadObserver();
            float forceAtWarning = 0, angleAtWarning = 0;
            SteeringFeelObservation feel = default;
            for (int sample = 0; sample < 150; sample++)
            {
                float alpha = .005f + sample * .0007f;
                float force = 2000 * (float)Math.Tanh(alpha / .04f);
                feel = new SteeringFeelObservation
                {
                    Loaded = true, FrontLoadN = 4000, SpeedMps = 30,
                    SteeringRadians = .03f + sample * .0005f, SlipAngleRadians = alpha,
                    EffortNm = FredSteeringFeel.EstimatedEffortNm(force, alpha, .324f)
                };
                observer.Observe(feel, .01f);
                if (forceAtWarning == 0 && observer.Warning > 0)
                { forceAtWarning = force; angleAtWarning = alpha; }
            }
            Need(forceAtWarning > 0 && forceAtWarning < 2000 && angleAtWarning < .1f,
                "Steering lightening must be observable before force saturation or a body-spin cue");
            Need(observer.EaseIncreasingSteer(.2f, .1f) < .2f, "Lightening must discourage piling on lock");
            Need(observer.EaseIncreasingSteer(-.2f, .1f) == -.2f, "Lightening must not prevent countersteering");
            feel.FrontLoadN = 1000;
            observer.Observe(feel, .01f);
            Need(observer.Warning == 0, "Axle unloading must not be diagnosed as lost grip");
            feel.Loaded = false;
            observer.Observe(feel, .01f);
            Need(observer.Warning == 0, "Airborne front wheels must not create a saturation warning");
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT") + "-fred-feel-checks.json",
                new JObject { ["passed"] = true, ["checks"] = checks,
                    ["formulaFeelDelaySeconds"] = formulaDelay, ["roadFeelDelaySeconds"] = roadDelay,
                    ["firstWarningSlipRadians"] = angleAtWarning, ["firstWarningLateralForceN"] = forceAtWarning,
                    ["scope"] = "Constructed estimated aligning-effort trend, distinct fast sensory channel, unloading/countersteer guards. Not measured human physiology or a calibrated F3 rack." }.ToString());
        }
    }
}
