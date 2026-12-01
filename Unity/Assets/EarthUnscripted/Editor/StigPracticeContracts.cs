using System;using System.IO;using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Editor
{
    public static class StigPracticeContracts
    {
        static void Need(bool value,string message){if(!value)throw new Exception(message);}
        static void Reject(Action action){bool refused=false;try{action();}catch(ArgumentException){refused=true;}catch(InvalidDataException){refused=true;}Need(refused,"Invalid memory was accepted");}
        public static void Run()
        {
            var memory=new StigRouteMemory("actual-route-car-weather-geometry",10000);
            Need(memory.Target(100,30,3)==30,"Empty memory changed target");memory.Observe(100);memory.Observe(101);Need(memory.ObservedCells==1,"Visited bins duplicated");
            memory.LearnRisk(500,20);Need(memory.CautionCells>0&&memory.Incidents==1,"Impact not learned");
            Need(memory.Target(490,30,3)<=14,"Remembered hazard did not reduce target");Need(memory.Target(300,30,3)<30,"No braking anticipation before learned section");Need(memory.Target(490,0,3)==0,"Memory raised a current zero safety target");
            float prior=memory.Target(490,30,3);memory.LearnRisk(500,20);Need(memory.Target(490,30,3)<prior,"Repeated impact did not make caution stronger");
            memory.FinishRun();var copy=new StigRouteMemory(memory.Context,10000);copy.Import(JObject.Parse(memory.Export().ToString()));Need(JToken.DeepEquals(copy.Export(),memory.Export()),"Roundtrip lost actual memory");Need(copy.RunsFinished==1,"Second run could not load completed run state");
            var wrong=memory.Export();wrong["context"]="another-route-or-car";Reject(()=>copy.Import(wrong));Need(JToken.DeepEquals(copy.Export(),memory.Export()),"Rejected import mutated prior memory");
            var corrupt=memory.Export();corrupt["capsMps"]["20"]=-1;Reject(()=>copy.Import(corrupt));
            Reject(()=>memory.LearnRisk(500,float.NaN));Reject(()=>memory.Target(0,30,0));Reject(()=>memory.Observe(-1));
            var isolated=new StigRouteMemory("other-context",10000);Need(isolated.CautionCells==0,"Experience leaked across context");
            Need(!NewbridgePrototype.NewbridgeWorld.OptionalJunctionResetBoundary(true,false,true,true,0),"Moving-world publication admitted");
            Need(!NewbridgePrototype.NewbridgeWorld.OptionalJunctionResetBoundary(false,true,true,true,0),"Unowned reset admitted");
            Need(!NewbridgePrototype.NewbridgeWorld.OptionalJunctionResetBoundary(true,true,true,true,1),"Fast actor reset admitted");
            Need(NewbridgePrototype.NewbridgeWorld.OptionalJunctionResetBoundary(true,true,true,true,0),"Explicit frozen reset refused");
            var ring=new NewbridgePrototype.IdleRingPlan(new UnityEngine.Vector2Int(10,-20));int count=ring.CellsInRing;
            Need(ring.Radius==256&&!ring.Detail,"Idle work did not start with nearby basics");
            for(int i=0;i<count;i++)ring.CompleteCell();Need(ring.Radius==256&&ring.Detail&&ring.Index==0,"Idle detail began before basics completed, or ring expanded early");
            var resumed=new NewbridgePrototype.IdleRingPlan(ring.Centre,ring.Ring,ring.Detail,ring.Index);Need(resumed.Current==ring.Current&&resumed.Detail,"Idle checkpoint lost stage");
            for(int i=0;i<count;i++)ring.CompleteCell();Need(ring.Radius==512&&!ring.Detail,"Idle work failed to expand after finishing details");
            Need(!NewbridgePrototype.NewbridgeWorld.IdleWorldCanStart(true,false,true,true),"Idle work started while moving");
            Need(!NewbridgePrototype.NewbridgeWorld.IdleWorldCanStart(true,true,false,true),"Idle work took foreground capacity");
            Need(!NewbridgePrototype.NewbridgeWorld.IdleWorldCanStart(true,false,false,false),"Idle work ignored budget");
            Need(NewbridgePrototype.NewbridgeWorld.IdleWorldCanStart(true,false,false,true),"Idle opportunity refused");
            var combined=new StigRouteMemory("combined",12000);combined.ImportShifted(memory.Export(),memory.Context,2000);Need(combined.Target(2490,30,3)<30&&combined.Target(490,30,3)==30,"Route-suffix caution transferred to wrong position");
            Reject(()=>new StigRouteMemory("wrong",12000).ImportShifted(memory.Export(),"wrong-old-context",2000));
            var route=new RoutePath(new GeoRegion{circuit=true,route=new[]{UnityEngine.Vector3.zero,new UnityEngine.Vector3(1000,0,0),new UnityEngine.Vector3(1000,0,1000)}});
            Need(UnityEngine.Mathf.Abs(StigRoadPractice.InitialRouteStation(route,new UnityEngine.Vector3(1000,30,500))-1500)<.01f,"Mid-route replay initialised at route start");
            Need(!StigRoadDriverV2.HoldHandbrakeForStop(.26439f,.0078f),"Positive turn-crawl target applied parking brake");
            Need(StigRoadDriverV2.HoldHandbrakeForStop(0,.0078f),"Explicit safety stop lost parking hold");
            Need(!StigRoadDriverV2.HoldHandbrakeForStop(10,0),"Standing start applied parking brake");
            Need(!StigRoadDriverV2.HoldHandbrakeForStop(0,2),"Moving stop used parking brake instead of service brake");
            Reject(()=>StigRoadDriverV2.HoldHandbrakeForStop(double.NaN,0));
            var takeup=new StigLowSpeedTakeup();float low=0,previous=0;
            for(int i=0;i<150;i++){low=takeup.Step(.25f,0,.07f,0,true,0,.1f);Need(low>=previous&&low-previous<=.079f,"Take-up was not a gentle bounded increase");previous=low;}
            Need(low==1&&takeup.Failed,"Full-power no-motion failure not detected");
            Need(takeup.Step(.25f,.3f,.07f,0,true,0,.1f)==.07f&&!takeup.Failed,"Take-up did not ease off after moving");
            for(int i=0;i<30;i++)takeup.Step(.25f,0,.07f,0,true,0,.1f);
            Need(takeup.Power>.07f,"Clutch take-up never increased ordinary request");
            float holding=takeup.Power;float maintained=takeup.Step(.25f,.24f,.02f,0,true,0,.1f);Need(maintained>=holding&&maintained<holding+.002f,"Crawl lost its established take-up torque on a tiny movement");
            Need(takeup.Step(0,0,0,1,true,0,.1f)==0&&takeup.Power==0,"Take-up overrode a real zero-target stop");
            Need(takeup.Step(.25f,0,0,0,false,0,.1f)==0,"Unsupported take-up admitted");
            Need(takeup.Step(.25f,0,0,0,true,.2f,.1f)==0,"Take-up fought powered wheel slip");
            memory.LearnTightTurn(500);Need(memory.ApproachWidth(500)==.25f&&memory.ApproachWidth(425)==.25f,"Tight turn did not retain approach change");
            for(int i=0;i<10;i++)memory.LearnTightTurn(500);Need(memory.ApproachWidth(500)==.75f,"Learned approach is not bounded");
            copy.Import(memory.Export());Need(copy.ApproachWidth(500)==.75f,"Wider approach lost at reload");
            var invalidWidth=memory.Export();invalidWidth["approachWidths"]["20"]=2;Reject(()=>copy.Import(invalidWidth));Need(copy.ApproachWidth(500)==.75f,"Rejected width import changed memory");
            Need(StigPracticeApproach.OutsideOffset(88,100,-90,.5f)>.49f,"Left turn did not widen right on approach");
            Need(StigPracticeApproach.OutsideOffset(88,100,90,.5f)<-.49f,"Right turn did not widen left on approach");
            Need(StigPracticeApproach.OutsideOffset(140,100,-90,.5f)==0,"Wider approach leaked beyond corner");
            Need(StigPracticeReverse.CanStart(true,0,.25f,true)&&!StigPracticeReverse.CanStart(true,0,0,true)&&!StigPracticeReverse.CanStart(false,0,.25f,true)&&!StigPracticeReverse.CanStart(true,2,.25f,true),"Reverse ignored a safety stop or moving actor");
            var pedals=new Core.AutomaticPedals();for(int i=0;i<5;i++)pedals.Tick(0,.2f,0,.1f,false);Need(pedals.Reverse&&pedals.Power<0,"Ordinary brake pedal did not select reverse");
            for(int i=0;i<10;i++)pedals.Tick(.5f,0,-1,.1f,true);Need(pedals.Reverse&&pedals.Brake>.4f&&pedals.Power==0,"Forward pedal did not brake reverse motion");
            for(int i=0;i<5;i++)pedals.Tick(.2f,0,0,.1f,false);Need(!pedals.Reverse&&pedals.Power>0,"Stopped ordinary pedals could not resume forward");
            var traction=new StigContactTraction();Need(traction.Step(.5f,3,true,0,false,2,.1f)==0,"Airborne driven wheel stopped a supported crawl");
            Need(traction.Step(.5f,4,true,0,true,.4f,.1f)==0,"Brief kerb recontact was treated as sustained wheelspin");
            for(int i=0;i<6;i++)traction.Step(.5f,4,true,0,true,.4f,.1f);Need(traction.Step(.5f,4,true,0,true,.4f,.1f)>.15f,"Sustained real wheelspin lost authority");
            Need(traction.Step(40,3,true,0,false,2,.1f)==0,"One airborne wheel caused a false high-speed wheelspin stop");
            Need(traction.Step(40,4,true,.4f,true,.4f,.1f)>.15f,"High-speed grounded wheelspin was ignored");
            Need(traction.Step(40,2,false,2,false,2,.1f)==2,"Lost support was hidden by airborne-wheel filtering");
            Need(StigRoadPractice.ProgressMetres(.1f)<.5f&&StigRoadPractice.ProgressMetres(30)==5,"Crawl movement is still mistaken for a5m stall");
            var turnPolicy=new RoadStudy.StigRoadPolicy(12,1,1);var sample=new RoadStudy.StigRoadPolicy.Sample{Time=1,Dt=.1,Speed=0,PreviewTarget=8,LiveSafetyTarget=6,Heading=1.4,LineError=1,Mass=1350,DriveForce=3000,BrakeForce=15000,Grip=1,LaneReady=true,ContactsUsable=true,LowSpeedManoeuvre=true};
            Need(turnPolicy.Step(sample).Target==1,"Sharp supported walking turn remained at a tiny tracking target");
            sample.Time+=.1;sample.LiveSafetyTarget=.2;Need(turnPolicy.Step(sample).Target<=.2,"Walking turn raised a live safety cap");
            sample.Time+=.1;sample.LiveSafetyTarget=0;Need(turnPolicy.Step(sample).Target==0,"Walking turn raised a live stop");
            sample.Time+=.1;sample.LiveSafetyTarget=6;sample.ContactsUsable=false;Need(turnPolicy.Step(sample).Target==0,"Walking turn ignored lost support");
            sample.Time+=.1;sample.ContactsUsable=true;sample.PoweredSlip=.3;Need(turnPolicy.Step(sample).Target==0,"Walking turn ignored actual driven-tyre slip");
            var street=new GeoRoad{kind="residential",roundabout=false};
            Need(UnityEngine.Mathf.Abs(BenchmarkEndurance.StigRoadTarget(street,0,1,true,out _)-44.704f)<.001f,"High-speed straight was still capped at20/30mph");
            Need(BenchmarkEndurance.StigRoadTarget(street,.3f,1,true,out string turnReason)<10&&turnReason=="own route curvature","Own turn did not reduce high-speed preview");
            Need(UnityEngine.Mathf.Abs(BenchmarkEndurance.StigRoadTarget(street,0,1,false,out _)-13.4112f)<.001f,"Ordinary non-test street cap changed");
            Need(BenchmarkEndurance.StigRoadTarget(null,0,1,true,out _)==0,"High-speed test raised unavailable-road target");
            Need(StigPracticeReverse.CorridorRetry(true,true,"car outside observed lane corridor"),"Explicit high-speed corridor exit cannot try checked reverse");
            Need(!StigPracticeReverse.CorridorRetry(false,true,"car outside observed lane corridor")&&!StigPracticeReverse.CorridorRetry(true,true,"actual traffic box overlaps admitted lane")&&!StigPracticeReverse.CorridorRetry(true,true,"traffic lane preview stale"),"Corridor recovery admitted another safety failure");
            var kerb=new StigKerbFeedback();Need(!StigKerbFeedback.OnKerb(false,"Footpaths")&&!StigKerbFeedback.OnKerb(true,"Road shoulders")&&StigKerbFeedback.OnKerb(true,"Footpaths"),"Kerb feedback confused airborne/shoulder contact");
            Need(kerb.Observe(true,5,.25f)==0&&kerb.Observe(false,5,.1f)==0,"Momentary kerb clip received sustained penalty");
            Need(kerb.Observe(true,0,.25f)==0,"Stationary waiting accumulated kerb penalty");
            kerb.Observe(true,5,.25f);float penalty=kerb.Observe(true,5,.25f);Need(penalty==.5f,"Sustained kerb contact produced no feedback");
            var kerbMemory=new StigRouteMemory("kerb",10000);float unchangedTarget=kerbMemory.Target(500,30,3);kerbMemory.LearnKerb(500,penalty,-1);Need(kerbMemory.FeedbackScore==-.5f&&kerbMemory.LineBias(500)<0,"Kerb penalty did not affect future line preference");
            Need(kerbMemory.Target(500,30,3)==unchangedTarget&&kerbMemory.Target(500,0,3)==0,"Kerb feedback introduced a stop/speed cap");
            var kerbCopy=new StigRouteMemory("kerb",10000);kerbCopy.Import(kerbMemory.Export());Need(kerbCopy.FeedbackScore==-.5f&&kerbCopy.LineBias(500)==kerbMemory.LineBias(500),"Kerb learning lost on reload");
            var invalidBias=kerbMemory.Export();invalidBias["lineBiasMetres"]["100"]=2;Reject(()=>kerbCopy.Import(invalidBias));Need(kerbCopy.LineBias(500)==kerbMemory.LineBias(500),"Rejected bias changed retained learning");
            Need(StigRoadPractice.DriverStorage("Fred")=="FredRoad","Fred road identity rejected");
            var fredContext=StigRoadPractice.DriverContext(new JObject{["route"]="test"},"Fred");Need(fredContext!=StigRoadPractice.DriverContext(new JObject{["route"]="test"},"Stig"),"Fred road memory leaked into Stig");
            Need(BenchmarkEndurance.StigRoadTarget(street,0,1,true,out _,.9f,true)>10000,"Uncapped road inherited speed ceiling");
            Need(BenchmarkEndurance.StigRoadTarget(street,.3f,1,true,out _,.9f,true)<10,"Uncapped road ignored corner braking");
            var mind=new FredDriverMind(.9,2033);var fredPolicy=new RoadStudy.StigRoadPolicy(12,1,1,.9,mind.Response);Need(object.ReferenceEquals(fredPolicy.Profile,mind.Response)==false&&fredPolicy.Profile.Skill==mind.Skill,"Fred road skill not applied");
            EngineVoicePreview.Run();
            string path=Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-practice-contracts.json";
            File.WriteAllText(path,new JObject{["passed"]=true,["checks"]=new JArray("empty memory preserves target","observed sections retained","impact lowers target","braking anticipation","never raises live safety target","repeat impact increases caution","next-run state roundtrip","context rejection is transactional","corrupt cap rejected","nonfinite and invalid observations rejected","contexts isolated","frozen reset admission","idle basics-detail-expand order","idle checkpoint resume","foreground/movement/budget preemption","qualified route-suffix transfer","mid-route initialization","positive crawl releases handbrake","explicit safety stops retained","gentle take-up and full-power failure","movement eases take-up","zero-stop/support/slip authority","retained bounded wider approach and transactional reload","outside-turn approach sign and extent","reverse admission","ordinary stopped reverse and forward pedal transitions","airborne-wheel slip exclusion at low/high speed","brief recontact grace","sustained grounded wheelspin and lost support authority","actual crawl progress recognition","bounded walking turn retains safety caps/stops/support/slip","high-speed straight without20/30mph caps","own-route curvature braking","ordinary road cap and missing-source authority","checked corridor-exit recovery isolated from actual hazards","sustained moving kerb feedback only","negative feedback changes line without stop/speed cap","kerb learning retained and invalid bias rejected")}.ToString());
        }
    }
}
