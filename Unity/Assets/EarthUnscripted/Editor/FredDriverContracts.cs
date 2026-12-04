using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Earth33.DriverResponse;

namespace EarthUnscripted.Editor
{
    // Constructed observations test decisions and persistence, not human calibration
    // or successful native slide recovery. Native ordinary-input driving is separate.
    public static class FredDriverContracts
    {
        static int checks;
        static void Need(bool value, string reason) { checks++; if (!value) throw new Exception("Fred: " + reason); }
        public static void Run()
        {
            Need(NamedCircuitPractice.HasOwnerFlag(new[]{FredCircuitPractice.Flag})&&!NamedCircuitPractice.HasOwnerFlag(new[]{"-earthUnscriptedBertCircuitPractice"}),"Only Fred retains explicit isolated-circuit boot admission");
            Need(!NamedCircuitPractice.HasOwnerFlag(new[]{"-earthUnscriptedDriverName","Fred"}),"Driver name alone cannot grant private circuit fixture admission");
            Need(NamedDriverExperience.Validate("Fred") == "Fred", "Named Fred unavailable");
            var human = DriverResponseProfile.CreateExperiential(1, 1, 1);
            Need(!human.IsIdealProfile && human.PerceptionDelaySeconds >= .12, "Human maximum has finite delay");
            Need(DriverResponseProfile.CreateExperiential(.9,.97,.9).PerceptionDelaySeconds < DriverResponseProfile.CreateExperiential(.9,.9,.9).PerceptionDelaySeconds, "Talent affects reactions");
            var mind = new FredDriverMind(); mind.ObserveVisibleConditions(1.12f, 1);
            for(int step=0;step<300;step++)mind.Observe(step*.01,.01f,150,15,5,0,.068f,.5f,.5f,0,4,false,true,0);
            Need(Math.Abs(mind.GripEstimate-1.12f)<.00001f&&mind.LimitObservations==0,"Normal geometric corner sideslip cannot teach lower friction");
            var initial = mind.Export(); var restored = FredDriverMind.Restore(initial);
            Need(JToken.DeepEquals(initial, restored.Export()), "Fresh mind round trip");
            float initialGrip = mind.GripEstimate;
            for (int step = 0; step < 200; step++) mind.Observe(step*.01,.01f,150,30,3,0,0,0,0,0,4,false,true,0);
            Need(mind.GripEstimate == initialGrip, "Low-demand cruising invents a lower grip limit");
            Need(mind.Skill == .9 && mind.NaturalAbility == .9, "Cruising or time alone rewards skill");
            for (int step = 0; step < 100; step++) mind.Observe(step*.01,.01f,150,25,8,-3,.12f,.7f,.3f,0,4,true,true,0);
            Need(mind.Recovering && mind.LimitObservations > 0, "Developing instability not recognised");
            float steer=.15f, throttle=.9f, brake=.7f;
            mind.CorrectSlide(-.1f,.3f,.2f,.5f,ref steer,ref throttle,ref brake);
            Need(steer<.15f&&throttle<=.4f&&brake<=.15f,"Oversteer correction must countersteer, ease wheelspin and avoid reflex heavy braking");
            for (int step = 0; step < 60; step++) mind.Observe(step*.01,.01f,180,25,4,0,0,.2f,.2f,0,4,false,true,0);
            Need(mind.Recoveries==1&&!mind.Recovering,"Stable controlled catch not recognised");
            Need(mind.RecoverySkill>.9&&mind.NaturalAbility==.9,"Recovery learns skill without changing talent");
            var passages = new JObject { ["passages"] = new JArray(new JObject { ["corner"]="fixture",["startSourceMetres"]=100,
                ["finishSourceMetres"]=300,["clean"]=true,["maximumLineErrorMetres"] = .2,["comparable"]=true,["gainConfirmedThisLap"]=true }) };
            mind.CompletePassages(passages,true);
            float afterLimit=mind.PaceAt(150);
            Need(afterLimit<1&&mind.PaceAt(600)==1,"One corner's limit must not cut every corner");
            mind.CompletePassages(passages,true);
            Need(mind.PaceAt(150)>afterLimit,"Clean passage must permit renewed limit exploration");
            Need(mind.Export(false)["paceBeliefs"] is JArray portable && portable.Count==0,"Portable understanding copies another route's corners");
            Need(FredDriverMind.Restore(mind.Export()).Skill==mind.Skill,"Learned skills lost on restore");
            var legacy=mind.Export();legacy["recipe"]="fred-experiential-driver-v1";legacy["gripEstimate"]=.68f;legacy["limitObservations"]=75;
            var migrated=FredDriverMind.Restore(legacy);Need(migrated.Skill==mind.Skill&&migrated.NaturalAbility==.9&&migrated.LimitObservations==0&&migrated.Export()["legacySenseDiagnostics"] is JObject,"Correct old grip inference without deleting Fred's acquired skills/history");
            var invalid=mind.Export();invalid["naturalAbility"]=.97;bool rejected=false;
            try{FredDriverMind.Restore(invalid);}catch(ArgumentException){rejected=true;}Need(rejected,"Fixed talent silently changed");
            double maximumNoise=0;
            for(int step=0;step<10000;step++) maximumNoise=Math.Max(maximumNoise,Math.Abs(mind.JudgementRatio(step*.1)-1));
            Need(maximumNoise<.002,"Judgement randomness too large");
            int quiet=0,gusts=0,gravel=0;float minimum=1;
            for(int lap=0;lap<10000;lap++)
            {
                var field=new MicroTrackField(2033,lap,4309);var replay=new MicroTrackField(2033,lap,4309);
                if(!field.Gust&&!field.Gravel)quiet++;if(field.Gust)gusts++;if(field.Gravel)gravel++;
                Need(field.Gust==replay.Gust&&field.GravelStation==replay.GravelStation,"Event seed not reproducible");
                minimum=Mathf.Min(minimum,field.GripScale(field.GravelStation,field.GravelSide));
                Need(field.GripScale(field.GravelStation+10,field.GravelSide)==1,"Gravel effect leaks beyond local patch");
            }
            Need(quiet>7000&&quiet<8000&&gusts<2200&&gravel<1100,"Most laps must have no scheduled disturbance");
            Need(minimum>=.97999f&&MicroTrackField.MaximumGustAcceleration<.04f,"Physical randomness exceeds small declared bounds");
            var ordinary=new RacingDriverV2(.9,.9);var fred=new RacingDriverV2(.9,.9);fred.EnableExperientialDriver();
            var portableFred=fred.ExportPortableUnderstanding();RacingDriverV2.ValidatePortableUnderstanding(portableFred);
            var another=new RacingDriverV2(.9,.9);another.EnableExperientialDriver();another.RestorePortableUnderstanding(portableFred);
            Need(another.Profile.NaturalAbility==.9&&another.CompletedLearningLaps==0,"Portable Fred transfer invalid");
            rejected=false;try{ordinary.RestorePortableUnderstanding(portableFred);}catch(System.IO.InvalidDataException){rejected=true;}
            Need(rejected,"Fred model imported into legacy driver");
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-fred-driver-checks.json",
                new JObject{["passed"]=true,["checks"]=checks,["quietLapsPer10000"]=quiet,["gustLapsPer10000"]=gusts,
                    ["gravelLapsPer10000"]=gravel,["minimumPatchGripScale"]=minimum,["maximumJudgementError"]=maximumNoise,
                    ["constructedRecoveries"]=mind.Recoveries,["scope"]="Synthetic observations, deterministic field bounds and knowledge isolation. Native human-like behaviour and recovery require driving qualification."}.ToString());
        }
    }
}
