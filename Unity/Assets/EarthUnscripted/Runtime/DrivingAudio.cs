using System;
using UnityEngine;

namespace EarthUnscripted
{
    [RequireComponent(typeof(AudioSource))]
    public sealed partial class DrivingAudio : MonoBehaviour
    {
        public VehicleController Car;
        public DriverInput Input;
        public PlayerProfile Profile;
        public bool Siren;
        // Spatial actor voices are explicitly opted in; ordinary player mix stays 2D.
        public bool SpatialVoice;
        public static DrivingAudio AttachActor(VehicleController car,DriverInput input,PlayerProfile profile,bool spatial=true)
        {
            if(!car||profile==null)throw new ArgumentNullException();
            var child=new GameObject("Physical actor audio");child.SetActive(false);child.transform.SetParent(car.transform,false);
            var audio=child.AddComponent<DrivingAudio>();audio.Car=car;audio.Input=input;audio.Profile=profile;audio.SpatialVoice=spatial;child.SetActive(true);return audio;
        }
        volatile float load,road,horn,siren,rpm,combustionLoad,starterSound;
        volatile bool combustionRunning;
        volatile Core.PhysicalEngineVoice engineVoice;
        readonly Core.PhysicalEngineVoiceSynth physicalVoice=new Core.PhysicalEngineVoiceSynth();
        float crashRequest,crashTarget,crash;
        float smoothLoad,smoothRoad,smoothHorn,smoothSiren,smoothRpm,smoothCombustionLoad;
        float parameterStep,impactStep;
        volatile bool crossPlaneV8, airCooledFlatFour;
        CamperRecordedEngine recordedEngine;
        RecordedPackEngine packEngine;
        VehiclePack enginePack;
        volatile bool packEngineReady;
        volatile bool recordedEngineReady;
        public bool UsesRecordedEngine => recordedEngineReady || packEngineReady;
        readonly Core.EngineSoundSynth combustion=new Core.EngineSoundSynth();
        readonly Core.RoadV8EngineRpm roadV8Rpm=new Core.RoadV8EngineRpm();
        public float EngineRpm=>rpm;
        double hornPhase,sirenPhase;
        volatile int sampleRate;
        bool audioConfigurationChanged;
        uint noise=1234567;
        GameSession owner;AudioSource output;AudioClip carrier;bool outputStarted;
        void Awake()
        {
            owner=GetComponent<GameSession>();
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            // The measured macOS HAL client exceeded its 1024-frame /21ms
            // deadline during streaming despite the synthesizer completing.
            // Add one buffer of headroom before any game output starts. Device
            // rate and voice synthesis stay unchanged; actors never reset audio.
            if(owner)
            {
                var configuration=AudioSettings.GetConfiguration();
                if(configuration.dspBufferSize<2048){configuration.dspBufferSize=2048;AudioSettings.Reset(configuration);}
            }
#endif
            sampleRate=AudioSettings.outputSampleRate;
            parameterStep=AudioParameterSmoother.Coefficient(sampleRate,4);
            impactStep=AudioParameterSmoother.Coefficient(sampleRate,2);
            output=GetComponent<AudioSource>();output.playOnAwake=false;output.loop=true;output.spatialBlend=0;
            if(!owner||owner.BootReady)StartOutputWhenReady();
        }
        void OnEnable(){AudioSettings.OnAudioConfigurationChanged+=ConfigurationChanged;if(outputStarted&&output)output.UnPause();}
        void OnDisable(){AudioSettings.OnAudioConfigurationChanged-=ConfigurationChanged;load=road=horn=siren=rpm=combustionLoad=starterSound=0;combustionRunning=false;tyreEdge=tyreSlide=tyreSpin=0;if(output)output.Pause();if(recordedEngine)recordedEngine.Tick(false,0,0,0);if(packEngine)packEngine.Tick(false,0,0,0);}
        void ConfigurationChanged(bool changed){audioConfigurationChanged=true;}
        void Start(){StartOutputWhenReady();}
        bool StartOutputWhenReady()
        {if(outputStarted)return true;if(owner&&!owner.BootReady)return false;carrier=AudioClip.Create("Earth Unscripted synthesis carrier",sampleRate,1,sampleRate,false);output.clip=carrier;output.Play();outputStarted=true;return true;}
        void OnDestroy(){if(carrier)Destroy(carrier);if(recordedEngine)Destroy(recordedEngine.gameObject);if(packEngine)Destroy(packEngine.gameObject);}
        void Update()
        {
            using var timing=WorkTelemetry.Measure("frame.audio",null,8);
            if(!StartOutputWhenReady())return;
            if(!Car||Profile==null){load=road=horn=siren=rpm=starterSound=0;tyreEdge=tyreSlide=tyreSpin=0;combustionRunning=false;if(recordedEngine)recordedEngine.Tick(false,0,0,0);if(packEngine)packEngine.Tick(false,0,0,0);return;}
            ConfigureSpatial(output,SpatialVoice);
            if(audioConfigurationChanged)
            {
                audioConfigurationChanged=false;sampleRate=Mathf.Max(8000,AudioSettings.outputSampleRate);
                parameterStep=AudioParameterSmoother.Coefficient(sampleRate,4);impactStep=AudioParameterSmoother.Coefficient(sampleRate,2);
                if(output&&!output.isPlaying)output.Play();
            }
            bool active=Time.timeScale>0;float speed=Car.AbsoluteSpeed;
            var selectedPack=VehiclePackLibrary.ForModel(Car.Metrics.Model);
            if(!ReferenceEquals(selectedPack,enginePack))
            {
                enginePack=selectedPack;roadV8Rpm.Reset();
                if(enginePack?.EngineAudio!=null && !packEngine)
                {
                    var child=new GameObject("Recorded pack engine");child.transform.SetParent(transform,false);
                    packEngine=child.AddComponent<RecordedPackEngine>();
                }
                if(packEngine)packEngine.Configure(enginePack?.EngineAudio);
            }
            packEngineReady=packEngine && packEngine.Ready;
            crossPlaneV8=Car.EngineLayout=="v8-crossplane";
            airCooledFlatFour=Car.EngineLayout=="flat4-aircooled";
            float throttle=Input?Input.Throttle:Mathf.Abs(Car.NetworkThrottle);
            combustionLoad=throttle;engineVoice=Core.PhysicalVehicleAudioRules.Voice(Car.Metrics.Model,Car.EngineLayout);
            if(airCooledFlatFour && !recordedEngine)
            {
                var child=new GameObject("Recorded VW engine");child.transform.SetParent(transform,false);
                recordedEngine=child.AddComponent<CamperRecordedEngine>();
            }
            recordedEngineReady=airCooledFlatFour && recordedEngine && recordedEngine.Ready;
            float targetRpm=900+Mathf.Repeat(speed*170,4000)+throttle*1050+Car.RearPowerSlip*1700;
            if (crossPlaneV8) targetRpm = Core.EngineSoundSynth.OffroadRpm(speed, throttle, Car.RearPowerSlip);
            if (airCooledFlatFour) targetRpm = Core.CamperAudioRules.Rpm(speed, throttle, Car.RearPowerSlip);
            if(packEngineReady&&enginePack.EngineAudio.RpmProfile=="road-v8")targetRpm=roadV8Rpm.Target(speed,throttle,Car.Metrics.Radius);
            bool firing=true;
            if(Car.PhysicalModelActive)
            {
                var actual=Car.CapturePhysicalAudioEngine();targetRpm=actual.Rpm;combustionLoad=actual.CombustionCommand;firing=actual.Running;
                // Actual shaft RPM includes neutral revs, wheelspin, finite shifts and rev-matching blips.
                // Do not fabricate idle RPM when a raw-manual engine stalls.
                rpm=active?Mathf.Clamp(targetRpm,0,20000):0;
                starterSound=active&&actual.Starter?Profile.volume*Profile.engineVolume*RaceRadioSpeech.EngineDuck*.025f:0;
            }
            else {rpm=active?Mathf.MoveTowards(rpm,Mathf.Clamp(targetRpm,850,7200),Time.deltaTime*9000):0;starterSound=0;}
            combustionRunning=active&&firing;
            if(recordedEngine)recordedEngine.SetSpatial(SpatialVoice);if(packEngine)packEngine.SetSpatial(SpatialVoice);
            if(recordedEngine)recordedEngine.Tick(combustionRunning && airCooledFlatFour && !packEngineReady,rpm,combustionLoad,Profile.volume*Profile.engineVolume*RaceRadioSpeech.EngineDuck);
            if(packEngine)packEngine.Tick(combustionRunning && packEngineReady,rpm,combustionLoad,Profile.volume*Profile.engineVolume*RaceRadioSpeech.EngineDuck);
            load=combustionRunning?( .12f+combustionLoad*.17f)*Profile.volume*Profile.engineVolume*RaceRadioSpeech.EngineDuck:0;UpdateTyreAudio(active,speed);
            horn=active&&Input&&Input.Horn?Profile.volume*.2f:0;siren=active&&Siren?Profile.volume*.09f:0;
        }
        public static void ConfigureSpatial(AudioSource source,bool spatial)
        {if(!source)return;source.spatialBlend=spatial?1:0;source.dopplerLevel=spatial?.35f:0;source.minDistance=4;source.maxDistance=160;source.rolloffMode=AudioRolloffMode.Logarithmic;source.velocityUpdateMode=AudioVelocityUpdateMode.Fixed;}
        public void Crash(float magnitude){if(Profile!=null)System.Threading.Interlocked.Exchange(ref crashRequest,Mathf.Clamp01(magnitude/20)*Profile.volume);}
        void OnAudioFilterRead(float[] data,int channels)
        {
            // Audio thread: no Unity API calls or allocations here.
            long auditStarted=FrameHitchAudit.Enabled?System.Diagnostics.Stopwatch.GetTimestamp():0;
            int rate=sampleRate;if(rate<1||channels<1){Array.Clear(data,0,data.Length);return;}
            float parameterCoefficient=parameterStep,impactCoefficient=impactStep;
            float amplitude=load,roadLevel=road,hornLevel=horn,sirenLevel=siren;
            float targetRpm=rpm,targetLoad=combustionLoad;bool firing=combustionRunning;Core.PhysicalEngineVoice voice=engineVoice;float starterLevel=starterSound;float spray=tyreSpray,grain=tyreGrain,tread=tyreTread,treadHz=tyreTreadHz,cutoff=tyreCutoffStep;float edge=tyreEdge,slide=tyreSlide,spin=tyreSpin,tone=tyreGripHz;float gripCoefficient=AudioParameterSmoother.Coefficient(rate,20);
            crashTarget=Math.Max(crashTarget,System.Threading.Interlocked.Exchange(ref crashRequest,0));
            for(int i=0;i<data.Length;i+=channels)
            {
                smoothLoad=AudioParameterSmoother.Step(smoothLoad,amplitude,parameterCoefficient);
                smoothRoad=AudioParameterSmoother.Step(smoothRoad,roadLevel,parameterCoefficient);
                smoothTyreSpray=AudioParameterSmoother.Step(smoothTyreSpray,spray,parameterCoefficient);smoothTyreGrain=AudioParameterSmoother.Step(smoothTyreGrain,grain,parameterCoefficient);smoothTyreTread=AudioParameterSmoother.Step(smoothTyreTread,tread,parameterCoefficient);smoothTyreHz=AudioParameterSmoother.Step(smoothTyreHz,treadHz,parameterCoefficient);
                smoothTyreEdge=AudioParameterSmoother.Step(smoothTyreEdge,edge,gripCoefficient);smoothTyreSlide=AudioParameterSmoother.Step(smoothTyreSlide,slide,gripCoefficient);smoothTyreSpin=AudioParameterSmoother.Step(smoothTyreSpin,spin,gripCoefficient);smoothTyreGripHz=AudioParameterSmoother.Step(smoothTyreGripHz,tone,gripCoefficient);
                smoothHorn=AudioParameterSmoother.Step(smoothHorn,hornLevel,parameterCoefficient);
                smoothSiren=AudioParameterSmoother.Step(smoothSiren,sirenLevel,parameterCoefficient);
                smoothRpm=AudioParameterSmoother.Step(smoothRpm,targetRpm,parameterCoefficient);
                smoothCombustionLoad=AudioParameterSmoother.Step(smoothCombustionLoad,targetLoad,parameterCoefficient);
                crash=AudioParameterSmoother.Step(crash,crashTarget,impactCoefficient);
                hornPhase+=170d/rate;sirenPhase+=1d/rate;
                noise^=noise<<13;noise^=noise>>17;noise^=noise<<5;float n=(noise/(float)uint.MaxValue)*2-1;
                float pulse=firing?physicalVoice.Sample(smoothRpm,smoothCombustionLoad,voice,rate)*1.8f:0;
                if(crossPlaneV8&&firing)pulse=combustion.Sample(smoothRpm,smoothCombustionLoad,rate)*2.5f;
                if(recordedEngineReady || packEngineReady)pulse=0; // Real engine audio comes from the two recorded loop sources.
                float sample=pulse*smoothLoad+(smoothHorn>.00001f?(float)(Math.Sin(hornPhase*Math.PI*2)+.3*Math.Sin(hornPhase*Math.PI*2*1.24))*smoothHorn:0)+tyreNoise.Sample(n,smoothRoad,smoothTyreSpray,smoothTyreGrain,smoothTyreTread,smoothTyreHz,cutoff,rate)+tyreGripNoise.Sample(n,smoothTyreEdge,smoothTyreSlide,smoothTyreSpin,smoothTyreGripHz,rate)+n*starterLevel*.35f+n*crash*.3f;
                if(smoothSiren>.00001f)sample+=(float)Math.Sin(sirenPhase*Math.PI*2*650+Math.Sin(sirenPhase*6)*110)*smoothSiren;
                crashTarget=Math.Max(0,crashTarget-1f/rate*2);sample=(float)Math.Tanh(sample);
                for(int c=0;c<channels;c++)data[i+c]=sample;
            }
            FrameHitchAudit.AudioCompleted(auditStarted,data.Length,channels,rate);
        }
    }
}
