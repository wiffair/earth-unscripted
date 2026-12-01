using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Explicit private native QA; ordinary beta startup guards remain mandatory.
    [DefaultExecutionOrder(-100)]
    public sealed class RuntimeQaBrakingPhysicsProof : MonoBehaviour
    {
        public const string Flag = "-earthUnscriptedBrakingPhysicsProof";
        public const string Recipe = "ActualBrookBraking/ProductionContactWeather/Grade5/InputsOnly/v7-model-correct-weather-supported-parking";
        public static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), Flag) >= 0;
        static string Value(string key) { var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,key);return i>=0&&i+1<a.Length?a[i+1]:null; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Isolate() { if(Requested) GameSession.SuppressAutomaticLaunch=true; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install() { if(Requested)new GameObject("Explicit private braking physics comparison").AddComponent<RuntimeQaBrakingPhysicsProof>(); }

        sealed class Spec
        {
            public string name; public float grade,wet,target=15,pedal=1,steer,massKg=1350; public int brakes,tyres,engine,gearing,repeat,model;public bool disableABS,raceWet; public string condition="stock";
            // Additive QA cohorts only; old groups never read these new state/classification inputs.
            public float coldPressureKpa=220,initialTemperatureC=20;public bool unpaved,allTerrain;
        }
        readonly List<Spec> specs=new List<Spec>();
        readonly JArray results=new JArray();readonly List<string> errors=new List<string>();
        GameObject stage,actor,metadata; Collider floor;VehicleController car;EnvironmentController weather;
        Material floorMaterial;GUIStyle hudStyle;
        Camera cameraView;StreamWriter csv,jsonl;string output,phase="startup",collisionFailure;int index=-1,tick,rows;
        float previousTimeScale,parkingDriftAtRelease,parkingSpeedAtRelease;bool clockOwned;
        float phaseAt,caseAt,brakeAt,startSpeed,pathLength,alongDistance,lateralDistance,maxLateral,settledSeconds,initialSettlingSeconds;Vector3 initialSettlingPosition;
        Vector3 forward,normal,right,startPosition,lastPosition,settlePosition;bool done,started;double deadline;JObject initial;Core.AutomaticPedals actualPedals;
        // Additive cohort only: no physical/timing changes to baseline/states/hardware.
        const string PowerLossRecipe="ActualBrookPowerLoss/FullPurchasedHardware/Natural100To80Coast/InputsOnly/v1";
        const string ColdFillRecipe="ActualBrookColdFill/Stock190220260kPa/NaturalNeutral100To80Coast/InputsOnly/v1";
        const string EffectsRecipe="ActualBrookTyreEffects/InitialSummer2095C/RoadAllTerrainPavedUnpaved/InputsOnly/v1";
        bool coldFill,effects;
        string MeasurementRecipe=>coldFill?ColdFillRecipe:effects?EffectsRecipe:powerLoss?PowerLossRecipe:Recipe;
        bool powerLoss;StreamWriter powerJsonl;JObject powerFixture;Core.PhysicalPowertrainConfig powerConfig;Core.PhysicalWheelMotion powerMotion;
        float powerLaunchAt,powerPreviousAt,powerPreviousSpeed,powerTargetAt,powerLiftAt,powerCoastUpperAt,powerCoastEndAt;
        int powerLiftGear;string powerLaunchSetup,powerLiftSetup;
        const float CoastLower=80f/3.6f;
        const float StopSpeed=.35f;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static void Need(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        void Start()
        {
            try
            {
                deadline=Time.realtimeSinceStartupAsDouble+1800;
                Need(!Application.isEditor && SinglePlayerBeta.Enabled && SinglePlayerBeta.OwnsSession && SinglePlayerBeta.StartupError==null,"Isolated owned beta native product required");
                Need(Guid.TryParseExact(Value("-earthUnscriptedBetaSmoke"),"N",out var token),"Exact private smoke GUID required");
                Need(SinglePlayerBeta.VerificationOutput!=null,"VerificationOutput missing");
                string expected=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+token.ToString("N")));
                Need(Path.GetFullPath(SinglePlayerBeta.VerificationOutput)==expected,"Smoke GUID/output mismatch");
                output=Path.Combine(expected,"braking-physics-proof");Need(!Directory.Exists(output),"Fresh proof output required");Directory.CreateDirectory(output);
                Need(Value("-screen-fullscreen")=="1" && Screen.fullScreen,"Explicit and observed fullscreen required");
                // Explicit admitted product ownership plus exact shared-profile path;
                // never broaden this to arbitrary data directories or owner storage.
                Need(PrivateBetaProductRoot.Active,"Admitted private product storage required");
                Need(Guid.TryParseExact(Value("-earthUnscriptedSharedProfile"),"N",out var shared),"Exact private shared-profile GUID required");
                var storage=PrivateBetaProductRoot.Describe();
                string sharedData=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedSharedProfile-"+shared.ToString("N"),"BetaData"));
                Need(Path.GetFullPath(SinglePlayerBeta.DataRoot)==sharedData,"Exact admitted shared-profile data required");
                Need(Path.GetFullPath(SinglePlayerBeta.ProductRoot)==Path.GetFullPath((string)storage["root"]),"Admitted product-root mismatch");
                Need(JToken.DeepEquals(JObject.Parse(File.ReadAllText(Path.Combine(expected,"private-product-root.json"))),storage),"Private storage witness mismatch");
                Need(GameSession.SuppressAutomaticLaunch && !FindAnyObjectByType<GameSession>(),"Bootstrap must be suppressed; no active GameSession permitted");
                Need(!FindAnyObjectByType<BetaSmokeVerification>(),"Competing default smoke driver; integrate explicit dispatch guard");
                Need(FindObjectsByType<VehicleController>(FindObjectsSortMode.None).Length==0,"No competing physical vehicle permitted");
                Need(Mathf.Abs(Time.fixedDeltaTime-.01f)<.000001f && Physics.simulationMode==SimulationMode.FixedUpdate,"Unmodified automatic100Hz physics required");
                Need((Physics.gravity-new Vector3(0,-9.81f,0)).sqrMagnitude<.000001f,"Unmodified production gravity required");
                previousTimeScale=Time.timeScale;Need(previousTimeScale==0||previousTimeScale==1,"Unexpected startup timescale");Time.timeScale=1;clockOwned=true; // Resume private paused startup before any actor/measurement; no accelerated clock.
                Application.runInBackground=true;
                Application.logMessageReceived+=OnLog;
                csv=new StreamWriter(Path.Combine(output,"steps.csv"));
                csv.WriteLine("tick,case,phase,fixedSeconds,signedSpeed,tangentSpeed,px,py,pz,vx,vy,vz,throttle,brake,steer,handbrake,appliedSteering,grip,wetness,damage,contacts,parking,brakeFactor,massKg,pathMetres,alongMetres,lateralMetres");
                jsonl=new StreamWriter(Path.Combine(output,"steps.jsonl"));
                // Never activate this metadata-only object: GameSession.Awake must NOT run.
                metadata=new GameObject("INACTIVE weather metadata; no session lifecycle");metadata.SetActive(false);
                var session=metadata.AddComponent<GameSession>();session.enabled=false;session.Weather=0;
                var environmentRoot=new GameObject("Disabled production weather sampler");environmentRoot.transform.SetParent(transform,false);
                weather=environmentRoot.AddComponent<EnvironmentController>();weather.enabled=false;weather.Session=session;
                Need(!metadata.activeInHierarchy && !session.isActiveAndEnabled && !weather.isActiveAndEnabled,"No session/weather Update lifecycle permitted");
                int repeats=3;
                string repeatArg=Value("-earthUnscriptedBrakingRepeats");
                if(repeatArg!=null)Need(int.TryParse(repeatArg,out repeats)&&repeats>=2&&repeats<=3,"Repeats must be2or3, with2declared abbreviated");
                for(int r=0;r<repeats;r++)
                {
                    specs.Add(new Spec{name="flat-dry15",repeat=r});
                    specs.Add(new Spec{name="uphill-dry15",grade=5,repeat=r});
                    specs.Add(new Spec{name="downhill-dry15",grade=-5,repeat=r});
                    specs.Add(new Spec{name="flat-wet15",wet=1,repeat=r});
                    specs.Add(new Spec{name="flat-dry25",target=25,repeat=r});
                    specs.Add(new Spec{name="flat-dry15-turn",steer=.2f,repeat=r});
                    specs.Add(new Spec{name="flat-dry15-pedal20-stock",pedal=.2f,repeat=r});
                    specs.Add(new Spec{name="flat-dry15-pedal20-upgraded",pedal=.2f,brakes=3,repeat=r});
                    specs.Add(new Spec{name="flat-dry100kmh",target=100f/3.6f,repeat=r});
                    specs.Add(new Spec{name="flat-wet80kmh",target=80f/3.6f,wet=1,repeat=r});
                    specs.Add(new Spec{name="flat-dry100kmh-ADAC1460kg-protocol",target=100f/3.6f,massKg=1460,repeat=r});
                    specs.Add(new Spec{name="flat-dry80kmh",target=80f/3.6f,repeat=r});
                    specs.Add(new Spec{name="flat-damp80kmh",target=80f/3.6f,wet=.5f,repeat=r});
                    specs.Add(new Spec{name="flat-wet80kmh-tyres3",target=80f/3.6f,wet=1,tyres=3,repeat=r});
                }
                specs.AddRange(new[]{
                    new Spec{name="summer-cold-dry15",condition="summer-cold"},
                    new Spec{name="winter-cold-dry15",condition="winter-cold"},
                    new Spec{name="summer-worn-wet15",condition="worn",wet=1},
                    new Spec{name="summer-low-pressure-dry15",condition="low-pressure"},
                    new Spec{name="summer-puncture-dry10",condition="puncture",target=10},
                    new Spec{name="wet15-turn",wet=1,steer=.2f},
                    new Spec{name="dry25-engine3",target=25,engine=3},
                    new Spec{name="dry25-gearing3",target=25,gearing=3}
                }.SelectMany(x=>Enumerable.Range(0,repeats).Select(r=>new Spec{name=x.name,condition=x.condition,wet=x.wet,steer=x.steer,target=x.target,engine=x.engine,gearing=x.gearing,repeat=r})));
                specs.AddRange(new[]{
                    new Spec{name="dry25-ABSoff",target=25,disableABS=true},
                    new Spec{name="wet15-ABSoff",wet=1,disableABS=true},
                    new Spec{name="meridian-stock25",model=1,massKg=1480,target=25},
                    new Spec{name="summit-stock25",model=2,massKg=1230,target=25},
                    new Spec{name="apex-dry25",model=3,massKg=780,target=25},
                    new Spec{name="apex-wet25-rain",model=3,massKg=780,target=25,wet=1,raceWet=true}
                }.SelectMany(x=>Enumerable.Range(0,repeats).Select(r=>new Spec{name=x.name,model=x.model,massKg=x.massKg,target=x.target,wet=x.wet,disableABS=x.disableABS,raceWet=x.raceWet,repeat=r})));
                string group=Value("-earthUnscriptedPhysicalCaseGroup");
                Need(group=="baseline"||group=="states"||group=="hardware"||group=="powerloss"||group=="coldfill"||group=="effects","Explicit physical fixture group baseline/states/hardware/powerloss/coldfill/effects required");
                coldFill=group=="coldfill";effects=group=="effects";
                if(coldFill||effects)Need(Core.PhysicalPowertrainConfig.Definition=="coupled-wheels8-pressure-brake-failure","Additive tyre-effects cohorts require explicitly reviewed common recipe8");
                powerLoss=group=="powerloss"||coldFill;
                if(powerLoss)
                {
                    Need(Core.PhysicalPowertrainConfig.Definition=="coupled-wheels8-pressure-brake-failure","Power-loss cohort requires the explicitly reviewed common recipe8");
                    specs.Clear();
                    for(int r=0;r<repeats;r++)foreach(string tune in new[]{"stock","upgraded"})foreach(string measurement in new[]{"stop100","coast-neutral100to80","coast-ingear100to80"})
                    {int level=tune=="upgraded"?3:0;specs.Add(new Spec{name="powerloss-"+tune+"-"+measurement,target=100f/3.6f,repeat=r,engine=level,gearing=level,tyres=level,brakes=level});}
                    if(coldFill)
                    {
                        specs.Clear();
                        for(int r=0;r<repeats;r++)foreach(float pressure in new[]{190f,220f,260f})
                            specs.Add(new Spec{name="coldfill-stock-"+pressure.ToString("F0",Inv)+"kpa-coast-neutral100to80",target=100f/3.6f,repeat=r,coldPressureKpa=pressure});
                    }
                    powerJsonl=new StreamWriter(Path.Combine(output,"powerloss-steps.jsonl"));
                }
                else if(effects)
                {
                    specs.Clear();
                    for(int r=0;r<repeats;r++)
                    {
                        specs.Add(new Spec{name="effects-summer20-road-paved-dry15",repeat=r});
                        specs.Add(new Spec{name="effects-summer95-road-paved-dry15",repeat=r,initialTemperatureC=95});
                        specs.Add(new Spec{name="effects-summer20-road-unpaved-dry15",repeat=r,unpaved=true});
                        specs.Add(new Spec{name="effects-summer20-allterrain-unpaved-dry15",repeat=r,unpaved=true,allTerrain=true});
                        specs.Add(new Spec{name="effects-summer20-allterrain-paved-dry15",repeat=r,allTerrain=true});
                    }
                }
                else
                {
                if(group!="hardware")specs.RemoveAll(x=>x.model!=0||x.disableABS);
                if(group=="hardware")specs.RemoveAll(x=>x.model==0&&!x.disableABS);
                if(group=="baseline")specs.RemoveAll(x=>x.condition!="stock"||x.engine>0||x.gearing>0||x.name=="wet15-turn");
                if(group=="states")specs.RemoveAll(x=>x.condition=="stock"&&x.engine==0&&x.gearing==0&&x.name!="wet15-turn");
                }
                initial=new JObject{["recipe"]=Recipe,["powertrainDefinition"]=Core.PhysicalPowertrainConfig.Definition,["roadTyreSurfaceVersion"]=RoadTyreSurface.Version,["roadTyreWetRelativeGrip"]=RoadTyreSurface.WetAsphaltRelativeGrip,["parkingProtocol"]="Actual suspension settling first: four contacts, parking applied and body speed<.02m/s for.5s; finite5s timeout. Then independent.5s parking-hold window retains strict.02m/.08mps budgets. No pose/velocity correction. Natural deflated-radius settling separately retained.",["tyreModelScope"]="Shared four-wheel rotational tyre/powertrain model with per-wheel compound/tread/temperature/wear/pressure/puncture. Coefficients include declared modelling assumptions; retained wet-asphalt and historical cold-fill pressure references require their own mass/tyre/load/speed/condition qualifications and do not establish a whole-car measured fit. Rigid tyre-collapse envelope and severe-strut-landing game proxy; no complete carcass/softbody or standing-water hydroplaning calibration. Native output verifies effects, not replica-car calibration.",["referenceMassScope"]="Extra1460kg case: ADAC GT86 2012 published1250kg empty + half420kg payload implies1460kg. Protocol inference, not direct measured total; fictional Brook mass proxy, not replica tyres/CG. Base cases1350kg unchanged.",["scope"]="Owned real collider platform; production stockBrook controller/factory/contact/weather sampling; explicit onRoad=true fixture classification; no geographic world or driving learner",["buildGUID"]=Application.buildGUID,["identifier"]=Application.identifier,["version"]=Application.version,["unityVersion"]=Application.unityVersion,["fixedDeltaTime"]=Time.fixedDeltaTime,["gravity"]=V(Physics.gravity),["timescale"]=Time.timeScale,["startupTimescale"]=previousTimeScale,["normalSpeedResumedBeforeActor"]=true,["requestedRepeats"]=repeats,["abbreviated"]=repeats<3,["fullscreenObserved"]=Screen.fullScreen,["verificationOutput"]=expected,["dataRoot"]=SinglePlayerBeta.DataRoot,["weatherConfiguration"]="Disabled production EnvironmentController; NetworkConditions sets dry/wet; ApplySurface samples at actual body; no shelter; inactive GameSession provides Weather=0 only",["collisionPolicy"]="Real factory/default chassis materials and actual fixture collisions retained; collision or lost support invalidates case and remains saved",["clockSemantics"]="Each FixedUpdate row observes preceding physics state; command fields apply to following controller/simulation step. First brake row marks transition at actual threshold crossing."};
                if(powerLoss)
                {
                    initial["recipe"]=PowerLossRecipe;initial["caseGroup"]="powerloss";initial["ambientTemperatureC"]=20;
                    initial["ambientSource"]="Explicit diagnostic weather-temperature input20C after disabled production surface sampling; other groups retain sampled12C";
                    initial["coastProtocol"]="Natural ordinary acceleration; lift at first observed >=100km/h. Measure falling100->80km/h crossings after lift. Neutral uses actual clutch/gear commands; in-gear holds the actual attained gear. No force, pose, velocity or clock correction.";
                    initial["fundingScope"]="Ephemeral private fixture: upgraded cohort receives7320testcredits and18realUpgrade transactions; no saved career or earned/UI-purchase claim";
                }
                if(coldFill||effects)
                {
                    initial["recipe"]=MeasurementRecipe;initial["caseGroup"]=group;initial["ambientTemperatureC"]=20;
                    initial["ambientSource"]="Explicit diagnostic ambient20C after unchanged disabled production weather sampling; tyre temperature/gas/wear evolve, never reset per step";
                    initial["scope"]="Actual stock1350kg Brook, owned collider floor, ordinary VehicleController force/contact/weather path and driver inputs; no geographic route/learner or saved career";
                    initial["casesPerRepeat"]=coldFill?3:5;initial["requestedCases"]=specs.Count;
                    if(coldFill)initial["fundingScope"]="Ephemeral stock Brook only; no test grant, upgrade transaction or saved career writes";
                    initial["classificationScope"]="Paved uses existing authored circuit support. Unpaved uses real suspension support named Terrain KW authored unpaved caseN, admitted via MarkSuspensionSurface(Terrain), RoadSurface=false and ordinary offroad/weather Grip composition; no additional force/grip correction";
                    initial["stateScope"]="ApplyPhysicalState once before supported rest: SummerRoad compound, Road/AllTerrain tread, selected cold fill, gas1/wear0/no puncture and initial20/95C. Full actual state/identity captured initially and every trace. No UI-purchase/ownership entitlement claim for fixture AllTerrain fit.";
                    initial["comparisonScope"]=coldFill?
                        "190/220/260kPa same stockcar/load/summerRoad/gas1/initial20C, natural neutral/open-clutch falling100->80kmh; historical constant50mph tyre/load/temperature evidence is unmatched, not measured Brook calibration. Grip penalties can affect acceleration; analyse actual coast work/body traces independently.":
                        "Five controls/repeat: Road20 vs95C on paved; Road vsAllTerrain on authored unpaved; shared Road20 paved plusAllTerrain20 paved controls. Surface and hot-state effects include actual evolving work/pressure/temperature; not a replica tyre fit or measured soil/sinkage model.";
                }
                File.WriteAllText(Path.Combine(output,"initial.json"),initial.ToString());
                var cameraRoot=new GameObject("Braking comparison camera");cameraRoot.transform.SetParent(transform,false);cameraView=cameraRoot.AddComponent<Camera>();cameraView.farClipPlane=2000;
                var sun=new GameObject("Fixture sun");sun.transform.SetParent(transform,false);sun.AddComponent<Light>().type=LightType.Directional;sun.transform.rotation=Quaternion.Euler(50,-25,0);
                started=true;NextCase();
            }
            catch(Exception e){Finish("startup-failed",e.ToString());}
        }
        void OnLog(string message,string stack,LogType type)
        {if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert){if(errors.Count<32)errors.Add(message+"\n"+stack);}}
        static JArray V(Vector3 p)=>new JArray(p.x,p.y,p.z);
        static JArray Q(Quaternion q)=>new JArray(q.x,q.y,q.z,q.w);
        static string F(float f)=>f.ToString("R",Inv);
        void Commands(float throttle,float brake,float steer,float handbrake=0)
        {car.NetworkThrottle=throttle;car.NetworkBrake=brake;car.NetworkSteer=steer;car.NetworkHandbrake=handbrake;}
        void NextCase()
        {
            if(floorMaterial)Destroy(floorMaterial);if(actor){actor.SetActive(false);Destroy(actor);}if(stage){stage.SetActive(false);Destroy(stage);}
            index++;if(index>=specs.Count){Finish("completed",null);return;}
            var s=specs[index];collisionFailure=null;pathLength=alongDistance=lateralDistance=maxLateral=0;
            float a=s.grade*Mathf.Deg2Rad;forward=new Vector3(0,Mathf.Sin(a),Mathf.Cos(a));normal=new Vector3(0,Mathf.Cos(a),-Mathf.Sin(a));right=Vector3.Cross(normal,forward);
            stage=new GameObject("Owned braking slab case"+index);
            var slab=GameObject.CreatePrimitive(PrimitiveType.Cube);slab.name=effects&&s.unpaved?"Terrain KW authored unpaved case"+index:"QA Authored circuit pavement case"+index;slab.transform.SetParent(stage.transform,false);
            slab.transform.rotation=Quaternion.LookRotation(forward,normal);slab.transform.position=-normal*.5f;slab.transform.localScale=new Vector3(200,1,1800);
            var renderShader=Shader.Find(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline&&UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.GetType().Name.Contains("HDRenderPipeline")?"HDRP/Lit":"Universal Render Pipeline/Lit");Need(renderShader&&renderShader.isSupported,"Supported fixture shader required");floorMaterial=new Material(renderShader);floorMaterial.SetColor("_BaseColor",new Color(.22f,.24f,.27f));slab.GetComponent<Renderer>().sharedMaterial=floorMaterial;
            VehicleObstacleWheels.MarkSuspensionSurface(slab,effects&&s.unpaved?"Terrain":"Authored circuit pavement");floor=slab.GetComponent<Collider>();Physics.SyncTransforms();
            actor=new GameObject("Actual stock Brook braking actor"+index);actor.layer=8;actor.transform.position=Vector3.up*.7f;
            var factory=typeof(GameSession).GetMethod("AddBootCollider",BindingFlags.Static|BindingFlags.NonPublic);Need(factory!=null,"Production collider factory missing");factory.Invoke(null,new object[]{actor,false});
            var owned=new Core.OwnedCar{model=s.model,brakes=s.brakes,tyres=s.tyres,engine=s.engine,gearing=s.gearing,raceTyres=new Core.RaceTyreState{compound=s.raceWet?Core.RaceCompound.Wet:Core.RaceCompound.Medium},raceSetup=new Core.RaceSetup{compound=s.raceWet?Core.RaceCompound.Wet:Core.RaceCompound.Medium}};if(powerLoss)owned=PowerLossOwned(s,MeasurementRecipe,out powerFixture);var visual=actor.AddComponent<CarVisual>();visual.Build(CarColours.Paint[0],true,s.model,owned.wheels,owned.bodyKit,owned.finish);
            car=actor.AddComponent<VehicleController>();car.Visual=visual;car.NetworkDriven=true;car.ParkingAutomaticEnabled=true;car.ApplyTuning(owned);if(s.disableABS)car.OverridePhysicalABSForVerification(false);
            var physical=car.SnapshotPhysicalState();
            foreach(var t in physical.tyres)
            {
                if(s.condition=="summer-cold"||s.condition=="winter-cold")t.temperatureC=0;
                if(s.condition=="winter-cold")t.compound=Core.PhysicalCompound.WinterRoad;
                if(s.condition=="worn")t.wear=.85f;
                if(s.condition=="low-pressure")t.gasFraction=.65f;
            }
            if(s.condition=="puncture"){physical.tyres[1].punctured=true;physical.tyres[1].gasFraction=.15f;}
            if(powerLoss)foreach(var t in physical.tyres){t.compound=Core.PhysicalCompound.SummerRoad;t.tread=Core.PhysicalTread.Road;t.temperatureC=20;t.wear=0;t.coldPressureKpa=coldFill?s.coldPressureKpa:220;t.gasFraction=1;t.punctured=false;}
            if(effects)foreach(var t in physical.tyres){t.compound=Core.PhysicalCompound.SummerRoad;t.tread=s.allTerrain?Core.PhysicalTread.AllTerrain:Core.PhysicalTread.Road;t.temperatureC=s.initialTemperatureC;t.wear=0;t.coldPressureKpa=220;t.gasFraction=1;t.punctured=false;}
            car.ApplyPhysicalState(physical);
            float factoryMass=car.Body.mass;Need(Mathf.Abs(factoryMass-Core.GarageRules.Catalogue[s.model].Mass)<.001f,"Expected factory mass");Need(s.massKg>=700&&s.massKg<=1800,"Declared test mass range");if(Mathf.Abs(s.massKg-factoryMass)>.001f){car.Body.mass=s.massKg;car.Body.ResetInertiaTensor();}
            actualPedals=(Core.AutomaticPedals)typeof(VehicleController).GetField("pedals",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(car);
            var input=actor.AddComponent<DriverInput>();input.enabled=false;input.Profile=new PlayerProfile();car.Input=input;
            Need(car.TryInitializeSupportedRest(Vector3.zero,Quaternion.identity,out string reason,out bool missing),"Supported rest failed: "+reason+" missing="+missing);
            Need(!car.Body.isKinematic&&car.Body.useGravity&&car.Metrics.Model==s.model&&Mathf.Abs(car.Body.mass-s.massKg)<.001f&&car.Damage==0,"Actual stock physics invariant");
            car.Crashed+=(severity,where)=>{if(phase=="accelerating"||phase=="braking"||(powerLoss&&phase=="coasting"))collisionFailure="Actual collision/landing damage callback severity="+F(severity)+" at "+where;};
            var sensor=actor.AddComponent<RuntimeQaBrakingCollisionSensor>();sensor.owner=this;
            SetWeather(s.wet);Commands(0,0,0);phase="settling";caseAt=phaseAt=Time.fixedTime;lastPosition=settlePosition=initialSettlingPosition=car.Body.position;settledSeconds=initialSettlingSeconds=0;parkingDriftAtRelease=parkingSpeedAtRelease=0;
            if(powerLoss)
            {
                powerConfig=(Core.PhysicalPowertrainConfig)typeof(VehicleController).GetField("physicalConfig",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(car);
                powerMotion=(Core.PhysicalWheelMotion)typeof(VehicleController).GetField("physicalMotion",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(car);
                powerLaunchAt=powerTargetAt=powerLiftAt=powerCoastUpperAt=powerCoastEndAt=-1;powerLiftGear=0;powerLiftSetup=null;powerLaunchSetup=car.PhysicalSetupIdentity;
                powerPreviousAt=Time.fixedTime;powerPreviousSpeed=0;car.PhysicalAmbientTemperatureC=20;
                Need(car.PhysicalModelActive&&Mathf.Abs(car.Body.linearDamping)<.0000001f,"Corrected physical path must have zero duplicate linear damping");
                File.WriteAllText(Path.Combine(output,"case-"+index+"-powerloss-fixture.json"),powerFixture.ToString());
            }
            var box=actor.GetComponent<BoxCollider>();
            File.WriteAllText(Path.Combine(output,"case-"+index+"-initial.json"),new JObject{["spec"]=JObject.FromObject(s),["physicalInitialState"]=JObject.FromObject(car.SnapshotPhysicalState()),["physicalSetupIdentity"]=car.PhysicalSetupIdentity,["mass"]=car.Body.mass,["factoryMassKg"]=factoryMass,["declaredTestBallastKg"]=s.massKg-factoryMass,["ballastDistribution"]="Mass proxy at unchanged factory COM; not a claimed replica of real occupant distribution",["COM"]=V(car.Body.centerOfMass),["inertia"]=V(car.Body.inertiaTensor),["colliderCentre"]=V(box.center),["colliderSize"]=V(box.size),["colliderMaterial"]=Material(box),["bodyPosition"]=V(car.Body.position),["bodyRotation"]=Q(car.Body.rotation),["powerFactor"]=car.PowerFactor,["brakeFactor"]=car.BrakeFactor,["tyreFactor"]=car.TyreFactor,["springFactor"]=car.SpringFactor,["damperFactor"]=car.DamperFactor,["friction"]=car.Grip,["supportNormal"]=V(normal),["surfaceLayer"]=slab.layer,["surfaceMaterial"]=Material(floor),["fixtureRoadClassificationInput"]=!(effects&&s.unpaved),["supportedRestWritesBeforeDriving"]=1,["physicalColliders"]=new JArray(actor.GetComponentsInChildren<Collider>().Select(c=>new JObject{["name"]=c.name,["type"]=c.GetType().Name,["enabled"]=c.enabled,["material"]=Material(c)}))}.ToString());
        }
        static JObject Material(Collider c)
        {var m=c.sharedMaterial;return m?new JObject{["name"]=m.name,["dynamicFriction"]=m.dynamicFriction,["staticFriction"]=m.staticFriction,["frictionCombine"]=m.frictionCombine.ToString()}:new JObject{["assigned"]=false,["meaning"]="Native project default; solver effects retained"};}
        void SetWeather(float wet)
        {
            weather.NetworkConditions(14,wet,wet,.12f,0);
            var state=weather.ApplySurface(car);car.RoadSurface=true;
            car.Grip=WeatherSurfaceRules.Grip(state,car.Metrics.Model==3,true)*car.TyreFactor;
            if(effects)
            {
                bool paved=!specs[index].unpaved;car.RoadSurface=paved;
                car.Grip=(paved?1:car.OffroadGripFactor)*WeatherSurfaceRules.Grip(state,false,paved)*car.TyreFactor;
            }
            if(coldFill||effects)car.PhysicalAmbientTemperatureC=20; // Ambient input only; no tyre-state reset.
            Need(Mathf.Abs(car.SurfaceWetness-wet)<.00001f,"Production weather sampling mismatch");
        }
        public void Collision(Collision c)
        {
            if(phase!="accelerating"&&phase!="braking"&&!(powerLoss&&phase=="coasting"))return;
            collisionFailure="Native collider contact: "+c.collider.name+" impulse="+c.impulse;
            if(jsonl!=null)jsonl.WriteLine(new JObject{["event"]="native-collision",["case"]=index,["tick"]=tick,["other"]=c.collider.name,["impulse"]=V(c.impulse),["relativeVelocity"]=V(c.relativeVelocity)}.ToString(Formatting.None));
        }
        void FixedUpdate()
        {
            if(!started||done)return;
            if(powerLoss){PowerLossFixedUpdate();return;}
            try
            {
                tick++;Need(rows<120000,"Trace bound exceeded");Need(Time.realtimeSinceStartupAsDouble<deadline,"Wall watchdog exceeded");Need(errors.Count==0,"Runtime error; see report");
                Need(Time.timeScale==1&&Mathf.Abs(Time.fixedDeltaTime-.01f)<.000001f,"Physics clock changed");
                Need(Mathf.Abs(car.Body.mass-specs[index].massKg)<.001f,"Declared physical test mass changed during case");
                var s=specs[index];SetWeather(s.wet);
                int contacts=car.WheelGrounded.Count(g=>g);
                if(phase=="braking")
                {
                    Vector3 delta=car.Body.position-lastPosition;pathLength+=Vector3.ProjectOnPlane(delta,normal).magnitude;
                    alongDistance=Vector3.Dot(car.Body.position-startPosition,forward);lateralDistance=Vector3.Dot(car.Body.position-startPosition,right);maxLateral=Mathf.Max(maxLateral,Mathf.Abs(lateralDistance));
                }
                lastPosition=car.Body.position;
                float tangentSpeed=Vector3.ProjectOnPlane(car.Body.linearVelocity,normal).magnitude;
                if(phase=="settling")
                {
                    Need(Time.fixedTime-phaseAt<5,"Initial physical suspension settling exceeded5s");
                    if(contacts==4&&car.ParkingBrakeApplied&&car.Body.linearVelocity.magnitude<.02f)settledSeconds+=Time.fixedDeltaTime;else settledSeconds=0;
                    if(settledSeconds>=.5f){initialSettlingSeconds=Time.fixedTime-phaseAt;phase="parking-hold";phaseAt=Time.fixedTime;settlePosition=car.Body.position;}
                }
                if(phase=="parking-hold"&&Time.fixedTime-phaseAt>=.5f)
                {
                    Need(contacts==4&&car.ParkingBrakeApplied,"Actual settled four-wheel support/parking missing");
                    parkingDriftAtRelease=(car.Body.position-settlePosition).magnitude;parkingSpeedAtRelease=car.Body.linearVelocity.magnitude;
                    Need(parkingDriftAtRelease<.02f&&parkingSpeedAtRelease<.08f,"Actual supported parking drift/speed exceeded .02m/.08mps before release");
                    car.ParkingAutomaticEnabled=false;phase="accelerating";phaseAt=Time.fixedTime;Commands(1,0,0);
                }
                else if(phase=="accelerating"&&Vector3.Dot(car.Body.linearVelocity,forward)>=s.target)
                {
                    startSpeed=tangentSpeed;brakeAt=Time.fixedTime;startPosition=lastPosition=car.Body.position;phase="braking";phaseAt=Time.fixedTime;Commands(0,s.pedal,s.steer);
                }
                else if(phase=="braking")Commands(0,s.pedal,s.steer);
                else if(phase=="accelerating")Commands(1,0,0);
                Trace(tangentSpeed,contacts);
                if(phase=="accelerating"||phase=="braking")
                {
                    string failure=collisionFailure;
                    if(contacts<4)failure=failure??"Lost actual wheel support";
                    if(car.ContactSurfaceNames.Any(n=>n!=floor.name))failure=failure??"Wheel support is not owned fixture";
                    if(phase=="braking"&&Mathf.Abs(startSpeed-s.target)>.25f)failure=failure??"Initial speed outside declared0.25m/s band";
                    if(car.Damage>.0001f)failure=failure??"Actual vehicle damage";
                    if(car.Reverse)failure=failure??"Reverse selected";
                    if(car.ParkingBrakeApplied&&(phase=="braking"||Time.fixedTime-phaseAt>.03f))failure=failure??"Parking applied during driving";
                    if(Mathf.Abs(Vector3.Dot(car.Body.position,right))>85||Mathf.Abs(Vector3.Dot(car.Body.position,forward))>850)failure=failure??"Fixture edge bound exceeded";
                    if(Time.fixedTime-caseAt>35)failure=failure??"Case timeout; target/stop was not achieved";
                    if(failure!=null){CompleteCase(false,failure,tangentSpeed);return;}
                    if(phase=="braking"&&tangentSpeed<=StopSpeed){CompleteCase(true,null,tangentSpeed);return;}
                }
            }
            catch(Exception e){Finish("failed",e.ToString());}
        }
        void Trace(float tangentSpeed,int contacts)
        {
            rows++;var s=specs[index];var p=car.Body.position;var v=car.Body.linearVelocity;
            csv.WriteLine(string.Join(",",new[]{tick.ToString(Inv),index.ToString(Inv),phase,F(Time.fixedTime),F(car.Speed),F(tangentSpeed),F(p.x),F(p.y),F(p.z),F(v.x),F(v.y),F(v.z),F(car.NetworkThrottle),F(car.NetworkBrake),F(car.NetworkSteer),F(car.NetworkHandbrake),F(car.Steering),F(car.Grip),F(car.SurfaceWetness),F(car.Damage),contacts.ToString(Inv),car.ParkingBrakeApplied?"1":"0",F(car.BrakeFactor),F(car.Body.mass),F(pathLength),F(alongDistance),F(lateralDistance)}));
            jsonl.WriteLine(new JObject{["tick"]=tick,["case"]=index,["phase"]=phase,["fixedTime"]=Time.fixedTime,["position"]=V(p),["rotation"]=Q(car.Body.rotation),["velocity"]=V(v),["angularVelocity"]=V(car.Body.angularVelocity),["tangentSpeed"]=tangentSpeed,["signedSpeed"]=car.Speed,["commandThrottle"]=car.NetworkThrottle,["commandBrake"]=car.NetworkBrake,["commandSteer"]=car.NetworkSteer,["commandHandbrake"]=car.NetworkHandbrake,["steeringDegrees"]=car.Steering,["actualPedalPowerPreviousStep"]=actualPedals.Power,["actualPedalBrakePreviousStep"]=actualPedals.Brake,["parkingApplied"]=car.ParkingBrakeApplied,["reverse"]=car.Reverse,["grip"]=car.Grip,["surfaceWetness"]=car.SurfaceWetness,["surfaceIce"]=car.SurfaceIce,["surfaceSnow"]=car.SurfaceSnow,["surfaceFrost"]=car.SurfaceFrost,["fixtureRoadClassificationInput"]=!(effects&&s.unpaved),["damage"]=car.Damage,["brakeFactor"]=car.BrakeFactor,["massKg"]=car.Body.mass,["normal"]=V(normal),["grounded"]=JArray.FromObject(car.WheelGrounded),["contactPoints"]=new JArray(car.ContactPoints.Select(V)),["contactNormals"]=new JArray(car.ContactNormals.Select(V)),["contactNames"]=JArray.FromObject(car.ContactSurfaceNames),["physicalPreviousControllerStep"]=VehiclePhysicsTelemetry.Capture(car),["queuedForcePreviousControllerStep"]=V(car.DiagnosticQueuedForce),["queuedTorquePreviousControllerStep"]=V(car.DiagnosticQueuedTorque),["preStepVelocity"]=V(car.DiagnosticBeforeVelocity),["powerSlip"]=JArray.FromObject(car.WheelSlip),["pathMetres"]=pathLength,["alongMetres"]=alongDistance,["lateralMetres"]=lateralDistance,["commandsApplyFollowingStep"]=true}.ToString(Formatting.None));
            if(rows%100==0){csv.Flush();jsonl.Flush();}
        }
        void CompleteCase(bool valid,string reason,float stopSpeed)
        {
            if(powerLoss){CompletePowerLossCase(valid,reason,stopSpeed);return;}
            results.Add(new JObject{["case"]=index,["spec"]=JObject.FromObject(specs[index]),["valid"]=valid,["failure"]=reason,["phaseAtEnd"]=phase,["actualMassKg"]=car.Body.mass,["initialPhysicalSettlingSeconds"]=initialSettlingSeconds,["initialSettlingDisplacement"]=V(settlePosition-initialSettlingPosition),["parkingMeasurementWindowSeconds"]=.5f,["parkingDriftBeforeReleaseMetres"]=parkingDriftAtRelease,["parkingSpeedBeforeReleaseMps"]=parkingSpeedAtRelease,["physicalFinalState"]=JObject.FromObject(car.SnapshotPhysicalState()),["physicalSetupIdentity"]=car.PhysicalSetupIdentity,["accelerationToTargetSeconds"]=phase=="braking"?(JToken)(brakeAt-caseAt-initialSettlingSeconds-.5f):JValue.CreateNull(),["actualInitialTangentSpeed"]=phase=="braking"?(JToken)startSpeed:JValue.CreateNull(),["stopThreshold"]=StopSpeed,["endTangentSpeed"]=stopSpeed,["brakingSeconds"]=phase=="braking"?(JToken)(Time.fixedTime-brakeAt):JValue.CreateNull(),["pathMetres"]=pathLength,["alongMetres"]=alongDistance,["maxLateralMetres"]=maxLateral,["damage"]=car.Damage,["collisionFailure"]=collisionFailure});
            csv.Flush();jsonl.Flush();File.WriteAllText(Path.Combine(output,"partial-results.json"),results.ToString());
            // Measurement is over. Retire the actor; no pose/velocity/force correction.
            actor.SetActive(false);phase="between-cases";NextCase();
        }
        static bool PowerLossUpgraded(Spec s)=>s.name.StartsWith("powerloss-upgraded-",StringComparison.Ordinal);
        static bool PowerLossCoast(Spec s)=>s.name.Contains("-coast-");
        static Core.OwnedCar PowerLossOwned(Spec s,string measurementRecipe,out JObject receipt)
        {
            var garage=Core.GarageRules.CreateDefault();int grant=PowerLossUpgraded(s)?7320:0,credits=1200+grant,debit=0;var ledger=new JArray();
            if(PowerLossUpgraded(s))for(int part=0;part<6;part++)for(int level=0;level<3;level++)
            {
                int price=Core.GarageRules.UpgradePrice(garage.Active,part);var tx=Core.GarageRules.Upgrade(garage,credits,part);
                Need(tx!=null&&tx.Credits==credits-price,"Actual garage upgrade transaction refused or price mismatch");
                credits=tx.Credits;garage=tx.Garage;debit+=price;ledger.Add(new JObject{["part"]=part,["level"]=garage.Active.Level(part),["debit"]=price,["creditsAfter"]=credits});
            }
            Need(credits==1200&&debit==grant&&ledger.Count==(PowerLossUpgraded(s)?18:0),"Explicit test funding ledger mismatch");
            for(int part=0;part<6;part++)Need(garage.Active.Level(part)==(PowerLossUpgraded(s)?3:0),"Actual six-component hardware level mismatch");
            var owned=garage.Active.Clone();owned.physicalState=Core.PhysicalVehicleState.Create(false,owned.tyres);owned.paint=PowerLossUpgraded(s)?1:0;
            Need(owned.engine==s.engine&&owned.gearing==s.gearing&&owned.tyres==s.tyres&&owned.brakes==s.brakes,"Fixture spec/actual hardware mismatch");
            if(measurementRecipe==ColdFillRecipe)foreach(var t in owned.physicalState.tyres)t.coldPressureKpa=s.coldPressureKpa;
            receipt=new JObject{["recipe"]=measurementRecipe,["ownedCar"]=JObject.FromObject(owned),["initialTestCredits"]=1200,["explicitTestGrant"]=grant,["upgradeDebit"]=debit,["finalTestCredits"]=credits,["actualUpgradeTransactions"]=ledger,["notEarnedCareerMoneyOrUiPurchases"]=true,["noProfileWrites"]=true,["freshTyres"]=new JObject{["compound"]="SummerRoad",["tread"]="Road",["temperatureC"]=20,["coldPressureKpa"]=s.coldPressureKpa,["wear"]=0,["gasFraction"]=1,["punctured"]=false}};
            return owned;
        }
        static float Crossing(float beforeAt,float beforeSpeed,float nowAt,float nowSpeed,float threshold)
        {float change=nowSpeed-beforeSpeed;return Mathf.Abs(change)<.000001f?nowAt:Mathf.Lerp(beforeAt,nowAt,Mathf.Clamp01((threshold-beforeSpeed)/change));}
        void PowerLossFixedUpdate()
        {
            try
            {
                tick++;Need(rows<120000,"Trace bound exceeded");Need(Time.realtimeSinceStartupAsDouble<deadline,"Wall watchdog exceeded");Need(errors.Count==0,"Runtime error; see report");
                Need(Time.timeScale==1&&Mathf.Abs(Time.fixedDeltaTime-.01f)<.000001f&&Physics.simulationMode==SimulationMode.FixedUpdate,"Physics clock changed");
                Need((Physics.gravity-new Vector3(0,-9.81f,0)).sqrMagnitude<.000001f,"Gravity changed");
                var s=specs[index];Need(s.model==0&&Mathf.Abs(car.Body.mass-1350)<.001f&&Mathf.Abs(car.Body.linearDamping)<.0000001f,"Declared Brook mass/physical damping changed");
                SetWeather(0);car.PhysicalAmbientTemperatureC=20; // Explicit fixed diagnostic weather input, not a tyre reset.
                int contacts=car.WheelGrounded.Count(g=>g);float now=Time.fixedTime,tangentSpeed=Vector3.ProjectOnPlane(car.Body.linearVelocity,normal).magnitude;
                if(phase=="braking"||phase=="coasting")
                {Vector3 delta=car.Body.position-lastPosition;pathLength+=Vector3.ProjectOnPlane(delta,normal).magnitude;alongDistance=Vector3.Dot(car.Body.position-startPosition,forward);lateralDistance=Vector3.Dot(car.Body.position-startPosition,right);maxLateral=Mathf.Max(maxLateral,Mathf.Abs(lateralDistance));}
                lastPosition=car.Body.position;
                if(phase=="settling")
                {
                    Need(now-phaseAt<5,"Initial physical suspension settling exceeded5s");
                    if(contacts==4&&car.ParkingBrakeApplied&&car.Body.linearVelocity.magnitude<.02f)settledSeconds+=Time.fixedDeltaTime;else settledSeconds=0;
                    if(settledSeconds>=.5f){initialSettlingSeconds=now-phaseAt;phase="parking-hold";phaseAt=now;settlePosition=car.Body.position;}
                }
                if(phase=="parking-hold"&&now-phaseAt>=.5f)
                {
                    Need(contacts==4&&car.ParkingBrakeApplied,"Actual settled four-wheel support/parking missing");parkingDriftAtRelease=(car.Body.position-settlePosition).magnitude;parkingSpeedAtRelease=car.Body.linearVelocity.magnitude;
                    Need(parkingDriftAtRelease<.02f&&parkingSpeedAtRelease<.08f,"Actual supported parking drift/speed exceeded .02m/.08mps before release");
                    car.ParkingAutomaticEnabled=false;phase="accelerating";phaseAt=now;powerLaunchAt=now;Commands(1,0,0);
                }
                else if(phase=="accelerating"&&Vector3.Dot(car.Body.linearVelocity,forward)>=s.target)
                {
                    powerTargetAt=Crossing(powerPreviousAt,powerPreviousSpeed,now,tangentSpeed,s.target);startSpeed=tangentSpeed;brakeAt=now;startPosition=lastPosition=car.Body.position;phaseAt=now;
                    if(PowerLossCoast(s))
                    {
                        powerLiftAt=now;powerLiftGear=car.PhysicalGear;Need(powerLiftGear>0,"Natural acceleration did not attain a forward gear");
                        car.PhysicalAutomatic=false;
                        if(s.name.Contains("-coast-neutral")){car.PhysicalRequestedGear=0;car.PhysicalClutchEngagement=0;}
                        else {car.PhysicalRequestedGear=powerLiftGear;car.PhysicalClutchEngagement=1;}
                        powerLiftSetup=car.PhysicalSetupIdentity;phase="coasting";Commands(0,0,0);
                    }
                    else {phase="braking";Commands(0,s.pedal,s.steer);}
                }
                else if(phase=="braking")Commands(0,s.pedal,s.steer);
                else if(phase=="coasting")
                {
                    Commands(0,0,0);
                    // Start the exact speed window on the FALLING100km/h crossing
                    // after natural lift/throttle decay. Driver/shift latency stays separately recorded.
                    if(powerCoastUpperAt<0&&powerPreviousSpeed>=s.target&&tangentSpeed<s.target)
                        powerCoastUpperAt=Crossing(powerPreviousAt,powerPreviousSpeed,now,tangentSpeed,s.target);
                    if(powerCoastUpperAt>=0&&powerPreviousSpeed>CoastLower&&tangentSpeed<=CoastLower)
                        powerCoastEndAt=Crossing(powerPreviousAt,powerPreviousSpeed,now,tangentSpeed,CoastLower);
                }
                else if(phase=="accelerating")Commands(1,0,0);
                Trace(tangentSpeed,contacts);TracePowerLoss(tangentSpeed,contacts);
                if(phase=="accelerating"||phase=="braking"||phase=="coasting")
                {
                    string failure=collisionFailure;
                    if(contacts<4)failure=failure??"Lost actual wheel support";
                    if(car.ContactSurfaceNames.Any(n=>n!=floor.name))failure=failure??"Wheel support is not owned fixture";
                    if((phase=="braking"||phase=="coasting")&&Mathf.Abs(startSpeed-s.target)>.25f)failure=failure??"Initial speed outside declared0.25m/s band";
                    if(car.Damage>.0001f)failure=failure??"Actual vehicle damage";if(car.Reverse)failure=failure??"Reverse selected";
                    if(car.ParkingBrakeApplied&&(phase!="accelerating"||now-phaseAt>.03f))failure=failure??"Parking applied during driving";
                    if(Mathf.Abs(Vector3.Dot(car.Body.position,right))>85||Mathf.Abs(Vector3.Dot(car.Body.position,forward))>850)failure=failure??"Fixture edge bound exceeded";
                    if(now-caseAt>90)failure=failure??"Power-loss case90s timeout";
                    if(failure!=null){CompleteCase(false,failure,tangentSpeed);return;}
                    if((phase=="braking"&&tangentSpeed<=StopSpeed)||(phase=="coasting"&&powerCoastEndAt>=0)){CompleteCase(true,null,tangentSpeed);return;}
                }
                powerPreviousAt=now;powerPreviousSpeed=tangentSpeed;
            }
            catch(Exception error){Finish("failed",error.ToString());}
        }
        void TracePowerLoss(float tangentSpeed,int contacts)
        {
            double shaft=0;for(int w=0;w<4;w++)shaft+=car.PhysicalWheelOmega[w]*powerConfig.Share(w)*powerConfig.Ratio(car.PhysicalGear);
            powerJsonl.WriteLine(new JObject{["tick"]=tick,["case"]=index,["phase"]=phase,["fixedTime"]=Time.fixedTime,["recipe"]=MeasurementRecipe,["bodyLinearDampingPerSecond"]=car.Body.linearDamping,["bodyAngularDampingPerSecond"]=car.Body.angularDamping,["sampledProductionSurfaceTemperatureC"]=weather.SurfaceTemperature,["ambientTemperatureC"]=car.PhysicalAmbientTemperatureC,["declaredDiagnosticAmbientOverride"]=true,["physicalAutomaticCommand"]=car.PhysicalAutomatic,["physicalRequestedGearCommand"]=car.PhysicalRequestedGear.HasValue?(JToken)car.PhysicalRequestedGear.Value:JValue.CreateNull(),["physicalClutchEngagementCommand"]=car.PhysicalClutchEngagement,["observedActualGearPreviousStep"]=car.PhysicalGear,["observedPendingGearPreviousStep"]=powerMotion.PendingGear,["observedShiftRemainingSecondsPreviousStep"]=powerMotion.ShiftRemaining,["observedActuatorThrottlePreviousStep"]=powerMotion.Throttle,["observedEngineRpmPreviousStep"]=car.PhysicalEngineRpm,["observedReflectedShaftRpmPreviousStep"]=shaft*30/Math.PI,["observedEndStepClutchSlipRpm"]=car.PhysicalEngineRpm-shaft*30/Math.PI,["clutchSlipMeaning"]="End completed step kinematic residual; not the exact slip/capacity at each internal coupling substep",["clutchTorqueNmPreviousStep"]=car.PhysicalClutchTorqueNm,["currentCommandsApplyFollowingStep"]=true,["consumedPreviousPower"]=actualPedals.Power,["consumedPreviousBrake"]=actualPedals.Brake,["currentRequestedThrottle"]=car.NetworkThrottle,["currentRequestedBrake"]=car.NetworkBrake,["currentRequestedHandbrake"]=car.NetworkHandbrake,["tangentSpeed"]=tangentSpeed,["contacts"]=contacts,["launchCommandAt"]=powerLaunchAt,["acceleration100CrossingAt"]=powerTargetAt,["liftCommandAt"]=powerLiftAt,["coastFalling100CrossingAt"]=powerCoastUpperAt,["coast80CrossingAt"]=powerCoastEndAt,["launchSetupIdentity"]=powerLaunchSetup,["liftInputModeSetupIdentity"]=powerLiftSetup,["currentSetupIdentity"]=car.PhysicalSetupIdentity,["joinToFullPhysicsTrace"]="steps.jsonl by tick+case; completed solver/body/tyres/work there"}.ToString(Formatting.None));
            if(rows%100==0)powerJsonl.Flush();
        }
        void CompletePowerLossCase(bool valid,string reason,float endSpeed)
        {
            bool coast=PowerLossCoast(specs[index]);var record=new JObject{["case"]=index,["spec"]=JObject.FromObject(specs[index]),["recipe"]=MeasurementRecipe,["valid"]=valid,["failure"]=reason,["phaseAtEnd"]=phase,["actualMassKg"]=car.Body.mass,["initialPhysicalSettlingSeconds"]=initialSettlingSeconds,["initialSettlingDisplacement"]=V(settlePosition-initialSettlingPosition),["parkingMeasurementWindowSeconds"]=.5f,["parkingDriftBeforeReleaseMetres"]=parkingDriftAtRelease,["parkingSpeedBeforeReleaseMps"]=parkingSpeedAtRelease,["physicalFinalState"]=JObject.FromObject(car.SnapshotPhysicalState()),["physicalSetupIdentity"]=car.PhysicalSetupIdentity,["accelerationToTargetSeconds"]=powerTargetAt>=0?(JToken)(powerTargetAt-powerLaunchAt):JValue.CreateNull(),["actualInitialTangentSpeed"]=startSpeed,["endTangentSpeed"]=endSpeed,["stopThreshold"]=coast?JValue.CreateNull():(JToken)StopSpeed,["brakingSeconds"]=!coast&&phase=="braking"?(JToken)(Time.fixedTime-brakeAt):JValue.CreateNull(),["pathMetres"]=pathLength,["pathMeaning"]=coast?"Travel after lift command, NOT stopping distance":"Travel after actual first brake command",["alongMetres"]=alongDistance,["maxLateralMetres"]=maxLateral,["damage"]=car.Damage,["collisionFailure"]=collisionFailure,["fixtureFunding"]=powerFixture,["launchCommandAt"]=powerLaunchAt,["acceleration100CrossingAt"]=powerTargetAt,["liftCommandAt"]=powerLiftAt,["actualGearAtLift"]=powerLiftGear,["coastFalling100CrossingAt"]=powerCoastUpperAt,["coast80CrossingAt"]=powerCoastEndAt,["coast100To80Seconds"]=coast&&powerCoastUpperAt>=0&&powerCoastEndAt>=0?(JToken)(powerCoastEndAt-powerCoastUpperAt):JValue.CreateNull(),["coastLiftToFalling100Seconds"]=coast&&powerCoastUpperAt>=0?(JToken)(powerCoastUpperAt-powerLiftAt):JValue.CreateNull(),["launchSetupIdentity"]=powerLaunchSetup,["liftInputModeSetupIdentity"]=powerLiftSetup,["bodyLinearDampingPerSecond"]=car.Body.linearDamping,["ambientTemperatureC"]=car.PhysicalAmbientTemperatureC,["timingScope"]="Linear interpolation between adjacent observed100Hz native body-speed samples; root must validate crossings independently. No pose/velocity/force/clock correction."};
            results.Add(record);csv.Flush();jsonl.Flush();powerJsonl.Flush();File.WriteAllText(Path.Combine(output,"partial-results.json"),results.ToString());
            actor.SetActive(false);phase="between-cases";NextCase();
        }

        void Update()
        {if(started&&!done&&Time.realtimeSinceStartupAsDouble>=deadline)Finish("failed","Wall watchdog exceeded");if(cameraView&&car){cameraView.transform.position=car.Body.position+new Vector3(15,12,-20);cameraView.transform.LookAt(car.Body.position);}}
        void Finish(string status,string error)
        {
            if(done)return;done=true;phase="finished";
            if(actor)actor.SetActive(false);
            if(error!=null){errors.Add(error);if(started&&index>=0&&index<specs.Count&&!results.OfType<JObject>().Any(r=>(int)r["case"]==index))results.Add(new JObject{["case"]=index,["spec"]=JObject.FromObject(specs[index]),["valid"]=false,["failure"]=error,["incomplete"]=true,["pathMetres"]=pathLength});}csv?.Dispose();jsonl?.Dispose();powerJsonl?.Dispose();Application.logMessageReceived-=OnLog;
            if(output==null&&SinglePlayerBeta.VerificationOutput!=null){output=Path.Combine(SinglePlayerBeta.VerificationOutput,"braking-physics-proof");Directory.CreateDirectory(output);}
            if(output!=null)
            {
                var summary=new JArray();foreach(var group in results.OfType<JObject>().GroupBy(r=>(string)r["spec"]["name"]))
                {var valid=group.Where(r=>(bool)r["valid"]).ToArray();var distances=valid.Select(r=>(double)r["pathMetres"]).ToArray();double mean=distances.Length==0?0:distances.Average();summary.Add(new JObject{["name"]=group.Key,["attempted"]=group.Count(),["valid"]=valid.Length,["pathMeanMetres"]=distances.Length>0?(JToken)mean:JValue.CreateNull(),["pathMinMetres"]=distances.Length>0?(JToken)distances.Min():JValue.CreateNull(),["pathMaxMetres"]=distances.Length>0?(JToken)distances.Max():JValue.CreateNull(),["pathStdDevMetres"]=distances.Length>0?(JToken)Math.Sqrt(distances.Select(d=>(d-mean)*(d-mean)).Average()):JValue.CreateNull(),["actualStartSpeeds"]=new JArray(valid.Select(r=>r["actualInitialTangentSpeed"]))});}
                File.WriteAllText(Path.Combine(output,"result.json"),new JObject{["status"]=status,["error"]=error,["recipe"]=MeasurementRecipe,["initial"]=initial,["attemptedCases"]=results.Count,["requestedCases"]=specs.Count,["allRequestedCasesValid"]=status=="completed"&&results.Count==specs.Count&&results.OfType<JObject>().All(r=>(bool)r["valid"])&&errors.Count==0,["cases"]=results,["summary"]=summary,["errors"]=JArray.FromObject(errors),["traceRows"]=rows,["incompleteCaseIndex"]=index,["interpretation"]="Measurements only; no expected ordering asserted. Inspect initial-speed variance, contact/collision failures, and JSONL. No claim of native verification until this actually runs."}.ToString());
            }
            if(powerLoss&&output!=null)File.WriteAllText(Path.Combine(output,"powerloss-scope.json"),new JObject{["recipe"]=MeasurementRecipe,["nativeAcceptanceClaim"]=false,["sourceRecipe"]=Core.PhysicalPowertrainConfig.Definition,["requestedCases"]=specs.Count,["scope"]="Raw actual diagnostic results require coordinator independent validation; no brochure time target, performance benchmark, tyre fit or final car acceptance implied."}.ToString());
            Application.Quit(status=="completed"&&errors.Count==0?0:2);
        }
        void OnGUI(){if(!started||done||index<0||index>=specs.Count)return;if(hudStyle==null)hudStyle=new GUIStyle(GUI.skin.box){fontSize=24,alignment=TextAnchor.MiddleLeft};GUI.Box(new Rect(20,50,780,130),"Physical braking test — "+(index+1)+"/"+specs.Count+"\n"+specs[index].name+" — "+phase+"\nSpeed "+(car?car.AbsoluteSpeed*3.6f:0).ToString("F1",Inv)+" km/h — "+specs[index].massKg+" kg",hudStyle);}
        void OnDestroy(){if(clockOwned)Time.timeScale=previousTimeScale;csv?.Dispose();jsonl?.Dispose();powerJsonl?.Dispose();Application.logMessageReceived-=OnLog;}
    }
    public sealed class RuntimeQaBrakingCollisionSensor : MonoBehaviour
    {
        public RuntimeQaBrakingPhysicsProof owner;
        void OnCollisionEnter(Collision c){if(owner)owner.Collision(c);}
        void OnCollisionStay(Collision c){if(owner)owner.Collision(c);}
    }
}
