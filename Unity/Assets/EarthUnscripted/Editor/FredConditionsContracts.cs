using System;
using System.IO;
using System.Linq;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Deliberately constructed visible cues and supported force observations.
    // These exercise anticipation, learning and migration, not wet lap performance.
    public static class FredConditionsContracts
    {
        static int checks;
        static void Need(bool value,string reason){checks++;if(!value)throw new Exception("Fred conditions: "+reason);}
        static FredEnvironmentCues Cues(string spec="summer-road",float temperature=15,float wear=0,float weather=1,string kind="dry",int service=1,bool paved=true,bool racing=false,string car="fixture-car")
            =>new FredEnvironmentCues{CarSetup=car,Specification=spec,TemperatureC=temperature,Wear=wear,VisibleWeatherGrip=weather,WeatherKind=kind,ServiceRevision=service,PavedContacts=paved,RacingTyres=racing,DeclaredDryGrip=1.05f};
        static JObject Passage()=>new JObject{["passages"]=new JArray(new JObject{["corner"]="same-corner",["startSourceMetres"]=100,["finishSourceMetres"]=200,["clean"]=true,["maximumLineErrorMetres"]=.1,["comparable"]=true})};
        public static void Run()
        {
            var mind=new FredDriverMind();var first=mind.ObserveEnvironment(Cues());float dry=mind.GripEstimate;
            Need(first.FirstInspection&&mind.ConditionsSummary["samples"].Value<int>()==1,"First tyre inspection missing");
            for(int sample=1;sample<=30;sample++)mind.ObserveEnvironment(Cues(weather:1-sample*.002f));
            Need((int)mind.ConditionsSummary["weatherChanges"]>=1&&mind.GripEstimate<dry*.97f,"Gradual mid-lap rain must accumulate; no lap boundary or slip required");
            var wet=mind.ObserveEnvironment(Cues(weather:.65f,kind:"wet"));
            Need(wet.WeatherChanged&&mind.GripEstimate<dry*.7f,"Visible heavy rain should reassess grip before a slide");
            mind.ObserveEnvironment(Cues(temperature:80,wear:.8f,service:1));float worn=mind.GripEstimate;
            var fitted=mind.ObserveEnvironment(Cues(temperature:15,wear:0,service:2));
            Need(fitted.FitChanged&&mind.GripUncertainty>=.099f,"Same-specification new tyre set must trigger expectation/uncertainty update");
            Need(mind.GripEstimate>worn,"Fresh road tyres should have an initial different expectation from a very worn set");
            Need(mind.ObserveEnvironment(Cues(spec:"winter-road",service:2)).SpecificationChanged,"Compound/tread/pressure specification change not recognised");
            var pace=new FredDriverMind();pace.ObserveEnvironment(Cues());pace.CompletePassages(Passage(),true);float dryPace=pace.PaceAt(150);
            Need(dryPace>1,"Dry corner pace fixture must learn");
            pace.ObserveEnvironment(Cues(weather:.65f,kind:"wet"));Need(pace.PaceAt(150)==1,"Dry corner pace must not automatically transfer to rain");
            pace.ObserveEnvironment(Cues());Need(pace.PaceAt(150)==dryPace,"Dry knowledge must survive a weather change");
            pace.ObserveEnvironment(Cues(car:"different-car"));Need(pace.PaceAt(150)==1,"Each car/setup needs its own validated corner pace");
            pace.ObserveEnvironment(Cues());Need(pace.PaceAt(150)==dryPace,"Returning to the first car must retain its learned pace");
            Need(((JArray)pace.Export(false)["paceBeliefs"]).Count==0,"Portable model must exclude route geometry");

            var memory=new FredEnvironmentKnowledge();memory.Observe(Cues(temperature:10));
            for(int sample=0;sample<1000;sample++)memory.RecordDemand(.65f,true,.01f,true);
            float cold=memory.Observe(Cues(temperature:10)).ExpectedGrip;
            memory.Observe(Cues(temperature:60));for(int sample=0;sample<1000;sample++)memory.RecordDemand(1.0f,true,.01f,true);
            float warm=memory.Observe(Cues(temperature:60)).ExpectedGrip;
            Need(warm>cold+.2f,"Driver must learn a tyre warm-up response from force evidence");
            memory.Observe(Cues(temperature:60,wear:.8f));for(int sample=0;sample<1000;sample++)memory.RecordDemand(.75f,true,.01f,true);
            Need(memory.Observe(Cues(temperature:60,wear:.8f)).ExpectedGrip<warm-.15f,"Worn tyre response must have distinct learned evidence");
            memory.Observe(Cues(temperature:60,weather:.65f,kind:"wet"));for(int sample=0;sample<1000;sample++)memory.RecordDemand(.4f,true,.01f,true);
            float learnedWet=memory.Observe(Cues(temperature:60,weather:.65f,kind:"wet")).ExpectedGrip;
            Need(learnedWet<.5f,"Wet response profile did not learn");
            var saved=memory.Export();var restored=FredEnvironmentKnowledge.Restore(saved);Need(JToken.DeepEquals(saved,restored.Export()),"Portable tyre/weather profile round-trip changed knowledge");
            Need(Math.Abs(restored.Observe(Cues(temperature:60,car:"different-car")).ExpectedGrip-warm)<.00001f,"Normalised tyre understanding must transfer across cars independently of car-specific pace");
            Need(Math.Abs(restored.Observe(Cues(temperature:60)).ExpectedGrip-warm)<.00001f,"Returning to dry tyres must restore dry evidence rather than wet experience");
            Need(restored.Observe(Cues(temperature:60,spec:"winter-road")).ExpectedGrip>.9f,"An untried compound must not inherit summer wet/old-tyre grip");
            var noLearn=new FredEnvironmentKnowledge();noLearn.Observe(Cues());for(int sample=0;sample<1000;sample++)noLearn.RecordDemand(.8f,true,.01f,false);
            Need(((JArray)noLearn.Export()["profiles"]).Count==0,"No-learning validation must not acquire portable tyre knowledge");
            var low=new FredEnvironmentKnowledge();low.Observe(Cues());for(int sample=0;sample<1000;sample++)low.RecordDemand(.2f,false,.01f,true);
            Need(((JArray)low.Export()["profiles"]).Count==0,"Cruising cannot establish maximum tyre grip");
            low.Observe(Cues(paved:false));for(int sample=0;sample<1000;sample++)low.RecordDemand(.7f,true,.01f,true);
            Need(((JArray)low.Export()["profiles"]).Count==0,"Off-road force must not train the paved tyre response");
            var race=new FredEnvironmentKnowledge();float raceCold=race.Observe(Cues(spec:"race-soft",temperature:15,racing:true)).ExpectedGrip;
            Need(race.Observe(Cues(spec:"race-soft",temperature:85,racing:true)).ExpectedGrip>raceCold,"Unfamiliar racing tyres need an uncertain warm-up expectation");
            var changed=pace.Export();changed["recipe"]="fred-experiential-driver-v2-dynamic-slip";changed.Remove("tyreWeatherKnowledge");changed.Remove("preAwarenessBelief");
            var migrated=FredDriverMind.Restore(changed);Need(migrated.Skill==pace.Skill&&migrated.NaturalAbility==pace.NaturalAbility&&JToken.DeepEquals(migrated.Export()["paceBeliefs"],pace.Export()["paceBeliefs"]),"V2 migration must preserve skills/talent and route knowledge");
            Need(migrated.Export()["preAwarenessBelief"] is JObject,"Legacy unscoped grip evidence must remain archived");
            var portableDriver=new RacingDriverV2();portableDriver.EnableExperientialDriver();var portable=portableDriver.ExportPortableUnderstanding();RacingDriverV2.ValidatePortableUnderstanding(portable);var other=new RacingDriverV2();other.EnableExperientialDriver();other.RestorePortableUnderstanding(portable);
            Need((string)other.ExportPortableUnderstanding()["experientialDriverV1"]?["recipe"]==FredDriverMind.Recipe,"Named portable driver model must carry awareness schema");
            var transitory=new FredDriverMind();transitory.ObserveEnvironment(Cues());
            for(int sample=0;sample<100;sample++)transitory.Observe(sample*.01,.01f,150,25,8,-3,.12f,.7f,.3f,0,4,true,true,0);
            transitory.CompletePassages(new JObject{["enabled"]=false},true);transitory.CompletePassages(Passage(),true);
            Need(transitory.PaceAt(150)>1,"An interrupted condition trial must not carry old transient limit flags into the next lap");
            var oldRoute=pace.Export();oldRoute["recipe"]="fred-experiential-driver-v1";var legacyRoute=FredDriverMind.Restore(oldRoute);
            Need(legacyRoute.Export()["legacySenseDiagnostics"]?["paceBeliefs"] is JArray&&legacyRoute.Export(false)["legacySenseDiagnostics"]?["paceBeliefs"]==null,"Legacy route diagnostics stay in checkpoints but cannot leak into portable tyre knowledge");
            var envelope=NamedDriverExperience.CreateFredMindEnvelope(pace.Export(false));
            Need((string)NamedDriverExperience.ReadFredMindEnvelope(envelope)["recipe"]==FredDriverMind.Recipe,"Driver-wide portable envelope failed validation");
            var diskEnvelope=DriverKnowledgeLibrary.Parse(envelope.ToString());
            Need((string)NamedDriverExperience.ReadFredMindEnvelope(diskEnvelope)["recipe"]==FredDriverMind.Recipe,"Portable mind must survive real JSON serialization, including UTC timestamps and single precision cues");
            var numeric=DriverKnowledgeLibrary.Seal(new JObject{["fraction"]=(float)1.09984,["updatedUtc"]="2026-11-27T17:23:16.7162680+00:00"});
            var diskNumeric=DriverKnowledgeLibrary.Parse(numeric.ToString());
            Need((string)diskNumeric["sha256"]==DriverKnowledgeLibrary.Digest(diskNumeric)&&diskNumeric["updatedUtc"].Type==JTokenType.String,"Knowledge checksum must be stable across disk round-trip without date coercion");
            var tampered=(JObject)diskEnvelope.DeepClone();tampered["mind"]["lineSkill"]=.95;bool tamperRejected=false;
            try{NamedDriverExperience.ReadFredMindEnvelope(tampered);}catch(InvalidDataException){tamperRejected=true;}
            Need(tamperRejected,"Persistence fix must still reject modified knowledge");
            var wrongDriver=(JObject)envelope.DeepClone();wrongDriver["driver"]="Bert";bool isolated=false;try{NamedDriverExperience.ReadFredMindEnvelope(wrongDriver);}catch(InvalidDataException){isolated=true;}Need(isolated,"Portable Fred mind must not cross named drivers");
            var routeDriver=new RacingDriverV2();routeDriver.EnableExperientialDriver();
            typeof(RacingDriverV2).GetField("fredMind",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(routeDriver,pace);
            typeof(RacingDriverV2).GetField("yawGain",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(routeDriver,1.2f);
            var retainedRoute=pace.Export()["paceBeliefs"].DeepClone();routeDriver.MergeFredPortableMind(mind.Export(false));
            var mergedMind=(FredDriverMind)typeof(RacingDriverV2).GetField("fredMind",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(routeDriver);
            Need(JToken.DeepEquals(retainedRoute,mergedMind.Export()["paceBeliefs"])&&mergedMind.Skill>=pace.Skill,"Driver-wide merge must retain route records and acquired skills");
            Need(Math.Abs((float)routeDriver.ExportPortableUnderstanding()["yawResponseGain"]-1.2f)<.00001f,"General driver skill transfer must not overwrite a car-specific steering calibration");
            var impulses=new FredGripEvidenceWindow();float acceptedLat=0,acceptedLong=0;
            for(int sample=0;sample<100;sample++)impulses.Observe(.01f,true,8,0,out acceptedLat,out acceptedLong);
            impulses.Observe(.01f,true,17,0,out acceptedLat,out acceptedLong);Need(acceptedLat<=8.001f,"One impulse cannot become a demonstrated tyre-force limit");
            Need(!FredGripEvidenceWindow.MotionConsistent(true,true,0,8,25,.32f),"Collision must exclude portable tyre evidence");
            Need(!FredGripEvidenceWindow.MotionConsistent(true,false,5,8,25,.32f),"Vertical kerb shock must exclude tyre evidence");
            Need(!FredGripEvidenceWindow.MotionConsistent(false,false,0,8,25,.32f),"Unloaded or loose contacts cannot establish paved tyre limits");
            Need(!FredGripEvidenceWindow.MotionConsistent(true,false,0,17,25,.32f),"Body shock inconsistent with sustained corner rotation must be excluded");
            Need(FredGripEvidenceWindow.MotionConsistent(true,false,0,8,25,.32f),"Steady supported cornering remains usable evidence");
            var impactMind=new FredDriverMind();impactMind.ObserveEnvironment(Cues());float beforeImpact=impactMind.GripEstimate;
            for(int sample=0;sample<100;sample++)impactMind.Observe(sample*.01,.01f,150,25,16,0,.12f,.7f,.3f,0,4,false,true,0,false);
            Need(Math.Abs(impactMind.GripEstimate-beforeImpact)<.00001f&&((JArray)impactMind.Export()["tyreWeatherKnowledge"]["profiles"]).Count==0,"Rejected impact forces must not alter current or portable grip beliefs");
            Need(CircuitStallRecovery.Stalled(.2f,6,false,3)&&!CircuitStallRecovery.Stalled(.2f,0,false,3)&&!CircuitStallRecovery.Stalled(.2f,6,true,3),"Stall recovery requires intended motion and physical coverage");
            Need(CircuitStallRecovery.TakeupPower(0)==.2f&&CircuitStallRecovery.TakeupPower(2)==1,"Stalled take-up must build power rather than remain capped at35percent");
            var invalid=memory.Export();((JObject)((JArray)invalid["profiles"])[0])["Ratio"]=-1;bool refused=false;try{FredEnvironmentKnowledge.Restore(invalid);}catch(ArgumentException){refused=true;}Need(refused,"Corrupt tyre memory must be refused");
            var practiceLap=new LapTracker(600,6){ContinueInvalidPracticeLap=true};practiceLap.Reset(599);
            practiceLap.Tick(.05f,0,true,20,true);LapEvent practiceEvent=LapEvent.None;
            for(int metre=1;metre<=600;metre++)practiceEvent=practiceLap.Tick(.05f,metre%600,metre!=100,20,true);
            Need(practiceEvent==LapEvent.Finished&&!practiceLap.LastValid&&practiceLap.CompletedLaps==1,"Practice must finish and retain invalidity after an off-track ordered gate");
            var strictLap=new LapTracker(600,6);strictLap.Reset(599);strictLap.Tick(.05f,0,true,20,true);
            for(int metre=1;metre<=100;metre++)practiceEvent=strictLap.Tick(.05f,metre,true&&metre!=100,20,true);
            Need(practiceEvent==LapEvent.Aborted,"Ordinary competition must retain strict checkpoint admission");
            Need(CircuitStallRecovery.Stalled(.1f,6,false,2)&&!CircuitStallRecovery.Stalled(.1f,6,true,2),"Two-wheel barrier hang must recover, streaming must still wait");
            var brakeCheckMind=new FredDriverMind();brakeCheckMind.ObserveEnvironment(Cues());
            for(int sample=0;sample<150;sample++)brakeCheckMind.Observe(sample*.01,.01f,50,24,0,-8,0,0,0,0,4,true,true,0,true,true);
            Need(((JArray)brakeCheckMind.Export()["tyreWeatherKnowledge"]["profiles"]).Count==1&&brakeCheckMind.GripEstimate<1,"Sustained supported ABS braking must inform grip without revealing exact friction");
            var legalOffsetRecovery=new FredRecoveryCoordinator();float legalThrottle=1,legalBrake=0;
            for(int step=0;step<100;step++)legalOffsetRecovery.Step(.01f,true,0,.09f,.2f,.1f,20,0,30,2.72f,.55f,.1f,0,ref legalThrottle,ref legalBrake,4,9);
            Need(!legalOffsetRecovery.Active,"Legal pavement offset and geometric body slip must not force a low-speed rejoin");
            FredKnowledgeFileRepair.RunIfRequested();
            string adapter=File.ReadAllText(Path.Combine(Application.dataPath,"EarthUnscripted/Runtime/VehicleController.FredEnvironment.cs"));
            Need(!adapter.Contains("PhysicalTyreMu")&&!adapter.Contains("PhysicalTyreModel")&&!adapter.Contains(".Friction("),"Driver cue adapter must not reveal live friction");
            string controller=File.ReadAllText(Path.Combine(Application.dataPath,"EarthUnscripted/Runtime/RacingDriverV2.cs"));
            Need(controller.Contains("clock>=nextEnvironmentObservation")&&controller.Contains("nextEnvironmentObservation=clock+.25"),"Awareness must be sampled during driving, not only at lap boundaries");
            File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-fred-conditions-checks.json",new JObject{["passed"]=true,["checks"]=checks,["learnedColdGrip"]=cold,["learnedWarmGrip"]=warm,["learnedWetGrip"]=learnedWet,["profilesRetained"]=((JArray)saved["profiles"]).Count,["scope"]="Constructed known tyre-service/visible-weather cues and supported physical-demand observations; persistence/migration and no-contact-friction boundary. Native driving verification separate."}.ToString());
        }
    }
}
