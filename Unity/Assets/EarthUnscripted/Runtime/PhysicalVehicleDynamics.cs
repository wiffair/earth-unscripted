using System;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    // Immutable capability definition and tyre snapshot. Analytic motor envelope, not measured acceleration.
    public sealed class PhysicalCapabilitySnapshot
    {
        readonly PhysicalPowertrainConfig config;readonly float damage,engineAvailability;readonly bool active;
        public readonly float BrakeForcePerUnitNewtons,GripMultiplier,MassKg,AeroForceCoefficient;
        public readonly string Identity;
        internal PhysicalCapabilitySnapshot(PhysicalPowertrainConfig c,float damage,float brake,float grip,float mass,string identity,bool active,float aeroForceCoefficient,float engineAvailability=1)
        {config=c;this.damage=damage;this.engineAvailability=engineAvailability;BrakeForcePerUnitNewtons=brake;GripMultiplier=grip;MassKg=mass;Identity=identity;this.active=active;AeroForceCoefficient=aeroForceCoefficient;}
        public float DriveForceNewtons(float speed)
        {
            if(!active||config==null)return 0;double best=0;
            best=config.SteadyDriveForceNewtons(speed,damage)*engineAvailability;
            return (float)Math.Min(best,Math.Max(0,MassKg*9.81*GripMultiplier*1.05));
        }
    }
    public sealed partial class VehicleController
    {
        Core.PhysicalVehicleState physicalState;
        Core.PhysicalPowertrainConfig physicalConfig;
        readonly Core.PhysicalWheelMotion physicalMotion=new Core.PhysicalWheelMotion();
        readonly Core.PhysicalWheelContact[] physicalContacts=new Core.PhysicalWheelContact[4];
        readonly Core.PhysicalWheelStep physicalStep=new Core.PhysicalWheelStep();
        readonly Vector3[] physicalForward=new Vector3[4],physicalRight=new Vector3[4],physicalGroundVelocity=new Vector3[4];
        string physicalSetupIdentity="legacy-vehicle";bool physicalVerificationHasDriven;
        float identityMass,identitySpring,identityDamper,identityBrake,identityLinearDamping,identityAngularDamping;
        Vector3 identityCom,identityInertia;Quaternion identityInertiaRotation;bool identityAutomaticInertia,havePhysicalIdentity,identityAutomatic,identityRequestedShiftAssistance,identityClutchAssistance;
        string identityImportedId,identityImportedVersion;Core.RaceSetup identityRaceSetup;
        readonly Transform[] physicalRaceEnvelope=new Transform[4];
        int physicalTyreLevel,physicalEngineLevel,physicalGearLevel,physicalDiffLevel;
        readonly bool[] physicalHasWeather=new bool[4];
        readonly float[] physicalWet=new float[4],physicalIce=new float[4],physicalFrost=new float[4],physicalSnow=new float[4];
        public void SetPhysicalWheelWeather(int index,float wet,float ice,float frost,float snow)
        {if(index<0||index>3)throw new ArgumentOutOfRangeException(nameof(index));if(float.IsNaN(wet)||float.IsInfinity(wet)||float.IsNaN(ice)||float.IsInfinity(ice)||float.IsNaN(frost)||float.IsInfinity(frost)||float.IsNaN(snow)||float.IsInfinity(snow))throw new ArgumentOutOfRangeException("wheel weather");physicalHasWeather[index]=true;physicalWet[index]=Mathf.Clamp01(wet);physicalIce[index]=Mathf.Clamp01(ice);physicalFrost[index]=Mathf.Clamp01(frost);physicalSnow[index]=Mathf.Clamp01(snow);}
        float PhysicalRadius(int i)
        {if(!PhysicalModelActive)return Metrics.Radius;var t=physicalState.tyres[i];float ratio=Mathf.Clamp01(t.GaugePressureKpa/Mathf.Max(1,t.coldPressureKpa));return Metrics.Radius*Mathf.Lerp(.86f,1,ratio);}
        float PhysicalRayLength(int i)=>Metrics.SuspensionRayLength-(Metrics.Radius-PhysicalRadius(i));
        void UpdatePhysicalWheelEnvelope(int i)
        {if(!PhysicalModelActive)return;float ratio=PhysicalRadius(i)/Metrics.Radius;var t=model==3?physicalRaceEnvelope[i]:null;if(t)t.localScale=new Vector3(1,ratio,ratio);}
        // Ambient input is explicit; owning weather adapter must set this from its actual conditions.
        public float PhysicalAmbientTemperatureC=20;
        public bool PhysicalAutomatic=true;public int? PhysicalRequestedGear;public float PhysicalClutchEngagement=1;
        public bool PhysicalRequestedShiftAssistance,PhysicalStartRequested;public bool PhysicalClutchAssistance=true;
        internal float PhysicalFrontDriveFraction=>(float)(physicalConfig?.FrontShare??0);
        public bool PhysicalModelActive=>physicalConfig!=null&&physicalState!=null;
        // Sole effective body aero K; reads actual admitted config and current wings.
        // Legacy/unconfigured actors retain their original .43/wing law.
        public bool IsRacingHardware=>Core.ImportedVehicleCatalogue.IsRacing(model);
        public float PhysicalAeroForceCoefficient=>Core.PhysicalAerodynamics.EffectiveCoefficient(PhysicalModelActive?physicalConfig.BaseAeroForceCoefficient:Core.PhysicalAerodynamics.LegacyCoefficient,IsRacingHardware,IsRacingHardware?RaceSetup.frontWing:0,IsRacingHardware?RaceSetup.rearWing:0)+.025f*(RaceSetup.engineCooling-1)+.015f*(RaceSetup.brakeCooling-1);
        // Sum of the actual body's existing speed-squared downforce forces.
        // F3 imports use the same axle-force coefficients as their planner. The trajectory uses this scalar estimate;
        // actual contact/support and local body forces remain authoritative.
        public float PhysicalDownforceCoefficient=>Core.Formula3Reference.IsModel(model)?Core.Formula3Reference.FrontDownforce(RaceSetup)+Core.Formula3Reference.RearDownforce(RaceSetup):model==3?(.8f+RaceSetup.frontWing)+(1+RaceSetup.rearWing):importedSettings==null?1.1f:0;
        // Explicit supported cohort for coordinator qualification; metadata alone
        // is not archive-byte acceptance, which the private native harness pins.
        public bool PhysicalTrackDriverSupported
        {
            get
            {
                if(!PhysicalModelActive)return false;
                if(importedSettings==null)
                {
                    if(model==0)return physicalConfig.MechanicalDefinition=="brook-compatible-legacy-envelope";
                    var builtIn=Core.PhysicalVehicleDefinitions.ForModel(model);
                    return model>0&&model<Core.ImportedVehicleCatalogue.BuiltInCount&&builtIn!=null&&physicalConfig.MechanicalDefinition==builtIn.Id;
                }
                if(Core.Formula3Reference.IsModel(model))return importedSettings.Version=="1.0.3"&&importedSettings.Revision==4&&physicalConfig.MechanicalDefinition==Core.Formula3Reference.Profile;
                bool bundled=importedSettings.Id=="earthunscripted.vw-splittie"||importedSettings.Id=="earthunscripted.hekla-formula-offroad";
                var definition=Core.PhysicalVehicleDefinitions.ForModel(model,importedSettings.Id);
                return bundled&&importedSettings.Version=="2.0.0"&&importedSettings.Revision==4&&definition!=null&&physicalConfig.MechanicalDefinition==definition.Id;
            }
        }
        public float PhysicalRevLimitRpm=>(float)(physicalConfig?.LimiterRpm??0);
        public float PhysicalEngineRpm=>(float)(physicalMotion.EngineOmega*30/Math.PI);
        public int PhysicalGear=>physicalMotion.Gear;
        public float PhysicalClutchTorqueNm=>(float)physicalStep.ClutchTorqueNm;
        public float PhysicalShaftTorqueNm=>(float)physicalStep.ShaftTorqueNm;
        public bool PhysicalABSFactoryEnabled=>physicalConfig?.AbsEnabled??false;
        public float PhysicalFrontBrakeBias=>(IsRacingHardware||importedSettings?.SetupHardware?.Has(Core.VehicleSetupControl.BrakeBias)==true)?RaceSetup.brakeBias:(float)(physicalConfig?.FixedFrontBrakeBias??.5);
        public double PhysicalCombustionWorkJ=>physicalStep.CombustionWorkJ;
        public double PhysicalEngineDragLossJ=>physicalStep.EngineDragLossJ;
        public double PhysicalClutchHeatJ=>physicalStep.ClutchHeatJ;
        public double PhysicalTransmissionLossJ=>physicalStep.TransmissionLossJ;
        public double PhysicalDifferentialLossJ=>physicalStep.DifferentialLossJ;
        public double PhysicalBrakeHeatJ=>physicalStep.BrakeHeatJ;
        public double PhysicalRollingHeatJ=>physicalStep.RollingHeatJ;
        public readonly float[] PhysicalBrakePressure=new float[4],PhysicalServiceBrakeTorqueNm=new float[4],PhysicalMeanContactCapacityN=new float[4];
        public readonly bool[] PhysicalABSIntervening=new bool[4];
        public readonly Vector3[] PhysicalAppliedTangentForceN=new Vector3[4];
        public readonly float[] PhysicalWheelOmega=new float[4],PhysicalLongitudinalForce=new float[4],PhysicalLateralForce=new float[4],PhysicalNormalLoad=new float[4],PhysicalTyreMu=new float[4],PhysicalSlipWorkJ=new float[4],PhysicalLongitudinalSlip=new float[4];
        public string PhysicalSetupIdentity
        {
            get {if(PhysicalModelActive&&Body&&PhysicalIdentityChanged())RefreshPhysicalIdentity();return physicalSetupIdentity;}
        }
        // Automatic attached-collider inertia is instantaneous car response: real
        // protective race-wheel travel/pressure changes it during ordinary laps.
        // Keep its mode/declared geometry recipe in setup identity, not its live
        // components. Explicit inertia overrides remain exact setup changes.
        // No Rigidbody, collider, support or tyre state is changed by this identity.
        bool PhysicalIdentityChanged()
        {
            if(!havePhysicalIdentity||Body.mass!=identityMass||SpringFactor!=identitySpring||DamperFactor!=identityDamper||BrakeFactor!=identityBrake||Body.linearDamping!=identityLinearDamping||Body.angularDamping!=identityAngularDamping||!Body.centerOfMass.Equals(identityCom)||Body.automaticInertiaTensor!=identityAutomaticInertia||(!identityAutomaticInertia&&(!Body.inertiaTensor.Equals(identityInertia)||!Body.inertiaTensorRotation.Equals(identityInertiaRotation)))||PhysicalAutomatic!=identityAutomatic||PhysicalRequestedShiftAssistance!=identityRequestedShiftAssistance||PhysicalClutchAssistance!=identityClutchAssistance||importedSettings?.Id!=identityImportedId||importedSettings?.Version!=identityImportedVersion)return true;
            var r=RaceSetup;var p=identityRaceSetup;
            if(r!=null&&p!=null&&(r.frontSpring!=p.frontSpring||r.rearSpring!=p.rearSpring||r.frontDamper!=p.frontDamper||r.rearDamper!=p.rearDamper||r.frontAntiRoll!=p.frontAntiRoll||r.rearAntiRoll!=p.rearAntiRoll||r.engineCooling!=p.engineCooling||r.brakeCooling!=p.brakeCooling||r.frontPressureKpa!=p.frontPressureKpa||r.rearPressureKpa!=p.rearPressureKpa||r.tyreCompound!=p.tyreCompound||r.tyreTread!=p.tyreTread))return true;
            return r==null||p==null||r.finalDrive!=p.finalDrive||r.brakeBias!=p.brakeBias||r.spring!=p.spring||r.differential!=p.differential||r.frontWing!=p.frontWing||r.rearWing!=p.rearWing||r.compound!=p.compound;
        }
        static string PhysicalF(float v)=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        static string PhysicalV(Vector3 v)=>PhysicalF(v.x)+","+PhysicalF(v.y)+","+PhysicalF(v.z);
        void RefreshPhysicalIdentity()
        {
            if(!PhysicalModelActive||!Body){physicalSetupIdentity="legacy-vehicle";havePhysicalIdentity=false;return;}
            identityMass=Body.mass;identitySpring=SpringFactor;identityDamper=DamperFactor;identityBrake=BrakeFactor;identityLinearDamping=Body.linearDamping;identityAngularDamping=Body.angularDamping;identityCom=Body.centerOfMass;identityAutomaticInertia=Body.automaticInertiaTensor;identityInertia=Body.inertiaTensor;identityInertiaRotation=Body.inertiaTensorRotation;identityAutomatic=PhysicalAutomatic;identityRequestedShiftAssistance=PhysicalRequestedShiftAssistance;identityClutchAssistance=PhysicalClutchAssistance;identityImportedId=importedSettings?.Id;identityImportedVersion=importedSettings?.Version;identityRaceSetup=RaceSetup?.Clone();havePhysicalIdentity=true;
            physicalSetupIdentity=physicalConfig.Identity+"|tyreFailure"+RayTyreFailureRecipe+"|"+physicalState.SpecificationIdentity()+"|brakes"+PhysicalF(BrakeFactor)+"|bias"+PhysicalF(PhysicalFrontBrakeBias)+"|mass"+PhysicalF(identityMass)+"|spring"+PhysicalF(SpringFactor)+"|damper"+PhysicalF(DamperFactor)+"|damping"+PhysicalF(identityLinearDamping)+","+PhysicalF(identityAngularDamping)+"|com"+PhysicalV(identityCom)+(identityAutomaticInertia?"|automaticInertia1|inertiaRecipeunity-attached-colliders1":"|automaticInertia0|inertia"+PhysicalV(identityInertia)+"|inertiaRotation"+PhysicalF(identityInertiaRotation.x)+","+PhysicalF(identityInertiaRotation.y)+","+PhysicalF(identityInertiaRotation.z)+","+PhysicalF(identityInertiaRotation.w))+"|automatic"+(PhysicalAutomatic?"1":"0")+"|requestedShiftAssist"+(PhysicalRequestedShiftAssistance?"1":"0")+"|clutchAssist"+(PhysicalClutchAssistance?"1":"0")+"|vehicleRecipe"+Core.VehicleDimensions.Recipe+"|import"+(identityImportedId??"built-in")+"@"+(identityImportedVersion??"")+"|race"+(identityRaceSetup?.Identity()??"none");
        }
        public float PhysicalGripMultiplier
        {
            get
            {
                if(!PhysicalModelActive)return Grip;double minimum=double.PositiveInfinity;
                double cornerMass=Body?Body.mass/4:337.5;
                for(int i=0;i<4;i++)
                {
                    bool paved=WheelGrounded[i]?PhysicalPavement(ContactSurfaceNames[i],RoadSurface):RoadSurface;
                    double load=PhysicalNormalLoad[i]>0?PhysicalNormalLoad[i]:cornerMass*9.81;
                    double mu=Core.PhysicalTyreModel.Friction(physicalState.tyres[i],load,physicalConfig.ReferenceLoadN,paved,physicalHasWeather[i]?physicalWet[i]:SurfaceWetness,physicalHasWeather[i]?physicalIce[i]:SurfaceIce,physicalHasWeather[i]?physicalFrost[i]:SurfaceFrost,physicalHasWeather[i]?physicalSnow[i]:SurfaceSnow,physicalTyreLevel,1.05)*PhysicalExternalGrip()*(1-Damage*.002f);
                    minimum=Math.Min(minimum,mu/1.05);
                }
                return (float)Math.Max(0,minimum);
            }
        }
        public PhysicalCapabilitySnapshot CapturePhysicalCapability()=>new PhysicalCapabilitySnapshot(physicalConfig,Damage,(float)((physicalConfig?.BrakeForcePerUnitNewtons??34000)*BrakeFactor*BrakeThermalAvailability),PhysicalGripMultiplier,Body?Body.mass:1350,PhysicalSetupIdentity,PhysicalModelActive,PhysicalAeroForceCoefficient,EngineThermalAvailability);
        public Core.PhysicalVehicleState SnapshotPhysicalState()=>physicalState?.Clone();
        public void ApplyPhysicalState(Core.PhysicalVehicleState state)
        {if(state==null)throw new ArgumentNullException(nameof(state));state.Validate(IsRacingHardware);physicalState=state.Clone();NotifyDriverTyreService();ResetPhysicalTyreLanding();SyncLegacyRaceTyres();RefreshPhysicalIdentity();}
        public void RepairPhysicalState(){physicalState?.Repair(Mathf.Clamp(PhysicalAmbientTemperatureC,-50,60));NotifyDriverTyreService();ResetPhysicalTyreLanding();SyncLegacyRaceTyres();}
        void ConfigurePhysical(Core.OwnedCar owned)
        {
            physicalTyreLevel=owned.tyres;physicalEngineLevel=owned.engine;physicalGearLevel=owned.gearing;physicalDiffLevel=owned.differential;
            double front=importedSettings==null?0:importedSettings.FrontDriveFraction;
            physicalConfig=new Core.PhysicalPowertrainConfig(model,Metrics.Radius,Core.GarageRules.Catalogue[model].Power,owned.engine,owned.gearing,owned.tyres,owned.differential,front,IsRacingHardware?RaceSetup.finalDrive:1,IsRacingHardware?RaceSetup.differential:.45,Core.GarageRules.Catalogue[model].Mass,definition:Core.PhysicalVehicleDefinitions.ForModel(model,importedSettings?.Id));
            var condition=owned.physicalState;
            if(condition==null)
            {
                condition=Core.Formula3Reference.IsModel(model)?Core.Formula3Reference.FactoryTyres(owned.raceTyres):Core.PhysicalVehicleState.Create(IsRacingHardware,owned.tyres,owned.raceTyres);
                if(importedSettings?.Id=="blackwood.hekla-formula-offroad"||importedSettings?.Id=="earthunscripted.hekla-formula-offroad")foreach(var tyre in condition.tyres)tyre.tread=Core.PhysicalTread.AllTerrain;
            }
            ApplyPhysicalState(condition);
            ResetPhysicalDrivingAssistHardware();
            for(int i=0;i<4;i++)physicalRaceEnvelope[i]=model==3?transform.Find("Race wheel collision"+i):null;
        }
        // Private mechanical-hardware experiment only, never an engine/version selector or a normal garage setting.
        internal void OverridePhysicalABSForVerification(bool enabled)
        {
            if(!SinglePlayerBeta.OwnsSession||SinglePlayerBeta.VerificationOutput==null||!PhysicalModelActive||!Body||AbsoluteSpeed>=.1f||physicalVerificationHasDriven)
                throw new InvalidOperationException("ABS hardware override requires a fresh stationary privately owned verification actor before driving");
            physicalConfig=new Core.PhysicalPowertrainConfig(model,Metrics.Radius,Core.GarageRules.Catalogue[model].Power,physicalEngineLevel,physicalGearLevel,physicalTyreLevel,physicalDiffLevel,physicalConfig.FrontShare,IsRacingHardware?RaceSetup.finalDrive:1,IsRacingHardware?RaceSetup.differential:.45,Core.GarageRules.Catalogue[model].Mass,enabled,physicalConfig.FixedFrontBrakeBias,Core.PhysicalVehicleDefinitions.ForModel(model,importedSettings?.Id));
            for(int i=0;i<4;i++){physicalMotion.BrakePressure[i]=1;physicalMotion.AbsValve[i]=default(Core.PhysicalAbsValveState);PhysicalBrakePressure[i]=0;PhysicalABSIntervening[i]=false;}
            ResetPhysicalDrivingAssistHardware();
            RefreshPhysicalIdentity();
        }
        void SyncLegacyRaceTyres()
        {
            if(!IsRacingHardware||physicalState==null)return;float temp=0,wear=0;foreach(var t in physicalState.tyres){temp+=t.temperatureC*.25f;wear+=t.wear*.25f;}RaceTyres.temperatureC=temp;RaceTyres.wear=wear;
        }
        void FitPhysicalRaceTyres()
        {
            if(!IsRacingHardware||physicalState==null)return;
            physicalState=Core.Formula3Reference.IsModel(model)?Core.Formula3Reference.FactoryTyres(RaceTyres):Core.PhysicalVehicleState.Create(true,physicalTyreLevel,RaceTyres);NotifyDriverTyreService();ResetPhysicalTyreLanding();
            physicalConfig=new Core.PhysicalPowertrainConfig(model,Metrics.Radius,Core.GarageRules.Catalogue[model].Power,physicalEngineLevel,physicalGearLevel,physicalTyreLevel,physicalDiffLevel,0,RaceSetup.finalDrive,RaceSetup.differential,Core.GarageRules.Catalogue[model].Mass);ResetPhysicalDrivingAssistHardware();RefreshPhysicalIdentity();
        }
        internal float DeclaredDryTyreGrip=>PhysicalExternalGrip()*(1+.04f*physicalTyreLevel);
        float PhysicalExternalGrip()
        {
            // Owner assignment remains public API. Divide ONLY its known legacy terms out once;
            // custom fixture grip overrides survive. Per-wheel model owns material/state/weather.
            float legacy=(RoadSurface?1:OffroadGripFactor)*WeatherSurfaceRules.Grip(new WeatherSurfaceState(SurfaceWetness,SurfaceIce,SurfaceFrost,SurfaceSnow,0),IsRacingHardware,RoadSurface)*TyreFactor;
            float residual=legacy>.00001f?Mathf.Max(0,Grip/legacy):0;
            return residual*Core.GarageRules.Catalogue[model].Grip;
        }
        static bool PhysicalPavement(string name,bool fallback)
        {
            if(string.IsNullOrEmpty(name))return fallback;
            if(name=="Runoff"||name=="Circuit gravel runoff"||name=="Terrain"||name.StartsWith("Terrain ",StringComparison.Ordinal)||name=="Valley terrain"||name=="Railway ballast"||name=="Finalized road embankments")return false;
            if(name=="Red kerbs"||name=="White kerbs"||name=="Road asphalt"||name=="Road shoulders"||name=="Footpaths"||name=="Footbridges / raised paths"||name=="Continuous road"||name=="Road shoulder"||name=="Mapped road"||name=="Bridge deck"||name=="Junction apron"||name=="Authored circuit pavement"||name.StartsWith("Finalized mapped asphalt",StringComparison.Ordinal))return true;
            return fallback; // QA pad/unknown physical material keeps its declared classification, not a guessed asphalt tag.
        }
        void BeginPhysicalContacts(){for(int i=0;i<4;i++){physicalContacts[i]=new Core.PhysicalWheelContact{BodyCornerMass=Body.mass/4,ExternalGrip=PhysicalExternalGrip(),Radius=PhysicalRadius(i),HasWeather=physicalHasWeather[i],Wet=physicalWet[i],Ice=physicalIce[i],Frost=physicalFrost[i],Snow=physicalSnow[i]};PhysicalNormalLoad[i]=0;}}
        void RecordPhysicalContact(int i,bool frame,Vector3 forward,Vector3 right,float load,float longitudinal,float lateral,Vector3 groundVelocity)
        {
            physicalGroundVelocity[i]=groundVelocity;physicalForward[i]=forward;physicalRight[i]=right;
            physicalContacts[i].Grounded=frame;physicalContacts[i].NormalLoad=frame?load:0;physicalContacts[i].LongitudinalSpeed=longitudinal;physicalContacts[i].LateralSpeed=lateral;
            physicalContacts[i].Paved=PhysicalPavement(ContactSurfaceNames[i],RoadSurface);PhysicalNormalLoad[i]=frame?load:0;
        }
        double automaticDriverTargetUntil=-1;float automaticDriverTarget;
        public void ObserveAutomaticDriverTarget(float target)
        {if(float.IsNaN(target)||float.IsInfinity(target)||target<0)throw new ArgumentException("Invalid driver target");automaticDriverTarget=target;automaticDriverTargetUntil=Time.unscaledTimeAsDouble+.5;}
        public double PhysicalDriverGearForce(float speed)=>physicalConfig!=null&&PhysicalGear>0?Core.PhysicalAutomaticGearChoice.WheelForce(physicalConfig,PhysicalGear,speed,Damage):0;
        public double PhysicalDriverEngineLossForce=>physicalConfig!=null&&PhysicalGear>0?Core.PhysicalPowertrainConfig.InternalFrictionTorqueNm(physicalMotion.EngineOmega)*physicalConfig.Ratio(PhysicalGear)*.92/physicalConfig.Radius:0;
        public double PhysicalDriverRollingForce
        {get{double force=0;for(int i=0;i<4;i++)if(physicalContacts[i].Grounded)force+=Core.PhysicalTyreModel.RollingCoefficient(physicalState.tyres[i],physicalContacts[i].Paved)*physicalContacts[i].NormalLoad;return force;}}
        Core.PhysicalAutomaticDemand AutomaticGearDemand()
        {
            double rolling=0;int contacts=0;bool limited=false;
            for(int i=0;i<4;i++)
            {
                var contact=physicalContacts[i];if(contact.Grounded){contacts++;rolling+=Core.PhysicalTyreModel.RollingCoefficient(physicalState.tyres[i],contact.Paved)*contact.NormalLoad;}
                if(physicalConfig.Share(i)>0&&(!contact.Grounded||WheelSlip[i]>.18f||PhysicalABSIntervening[i]))limited=true;
            }
            double roadLoad=rolling+PhysicalAeroForceCoefficient*AbsoluteSpeed*AbsoluteSpeed+Body.mass*Body.linearDamping*AbsoluteSpeed-Body.mass*Vector3.Dot(Physics.gravity,transform.forward);
            return new Core.PhysicalAutomaticDemand{Known=true,Throttle=Mathf.Clamp01(pedals.Power),Brake=pedals.Brake,RoadLoadNewtons=roadLoad,LateralAcceleration=Mathf.Abs(Speed*Body.angularVelocity.y),TractionLimited=limited||contacts<3,DriverTargetKnown=Time.unscaledTimeAsDouble<=automaticDriverTargetUntil,DriverTargetMps=automaticDriverTarget};
        }
        void RunPhysicalContacts(float dt,float handbrake,bool parkingSupported,ref bool allParkingForces)
        {
            if(AbsoluteSpeed>=.1f)physicalVerificationHasDriven=true;
            if(obstacleWheels)obstacleWheels.SamplePhysicalObstacleContacts(this,pedals.Power,physicalContacts);
            if(MicroConditions)for(int wheel=0;wheel<4;wheel++)if(physicalContacts[wheel].Grounded)
                physicalContacts[wheel].ExternalGrip*=MicroConditions.WheelGripScale(ContactPoints[wheel]);
            InvalidatePhysicalShiftObservation();
            Core.PhysicalCoupledWheelModel.Step(physicalConfig,physicalMotion,physicalState,physicalContacts,physicalStep,dt,pedals.Power,pedals.Brake,Mathf.Max(handbrake,ParkingBrakeApplied?1:0),BrakeFactor*BrakeThermalAvailability,PhysicalFrontBrakeBias,SurfaceWetness,SurfaceIce,SurfaceFrost,SurfaceSnow,Mathf.Clamp(PhysicalAmbientTemperatureC,-50,60),Damage,-1,PhysicalAutomatic,PhysicalRequestedGear,PhysicalClutchEngagement,PhysicalRequestedShiftAssistance,PhysicalClutchAssistance,PhysicalStartRequested,AutomaticGearDemand(),EngineThermalAvailability);
            RecordPhysicalShiftObservation(Mathf.Max(handbrake,ParkingBrakeApplied?1:0));
            for(int i=0;i<4;i++)
            {
                PhysicalMeanContactCapacityN[i]=(float)physicalStep.MeanContactCapacityN[i];PhysicalBrakePressure[i]=(float)physicalStep.BrakePressure[i];PhysicalServiceBrakeTorqueNm[i]=(float)physicalStep.ServiceBrakeTorqueNm[i];PhysicalABSIntervening[i]=physicalStep.AbsIntervening[i];PhysicalWheelOmega[i]=(float)physicalMotion.Omega[i];PhysicalLongitudinalForce[i]=(float)physicalStep.LongitudinalForce[i];PhysicalLateralForce[i]=(float)physicalStep.LateralForce[i];PhysicalTyreMu[i]=(float)physicalStep.Mu[i];PhysicalSlipWorkJ[i]=(float)physicalStep.SlipHeatJ[i];PhysicalLongitudinalSlip[i]=(float)physicalStep.SlipRatio[i];WheelSlip[i]=Mathf.Max(0,PhysicalLongitudinalSlip[i]*Mathf.Sign(pedals.Power));
                PhysicalAppliedTangentForceN[i]=Vector3.zero;
                if(physicalContacts[i].Grounded)
                {
                    if(ParkingBrakeApplied&&parkingSupported)
                    {var relative=Body.GetPointVelocity(ContactPoints[i])-physicalGroundVelocity[i];var needed=ParkingRequiredForce(relative,ContactNormals[i],PhysicalNormalLoad[i]);float cap=PhysicalNormalLoad[i]*PhysicalTyreMu[i];PhysicalAppliedTangentForceN[i]=Vector3.ClampMagnitude(needed,cap);Body.AddForceAtPosition(PhysicalAppliedTangentForceN[i],ContactPoints[i]);allParkingForces&=needed.magnitude<=cap+.01f;}
                    else {PhysicalAppliedTangentForceN[i]=physicalForward[i]*PhysicalLongitudinalForce[i]+physicalRight[i]*PhysicalLateralForce[i];Body.AddForceAtPosition(PhysicalAppliedTangentForceN[i],ContactPoints[i]);}
                }
            }
            if(obstacleWheels)obstacleWheels.ApplyPhysicalObstacleForces(this,physicalStep.ObstacleForce);
            SyncLegacyRaceTyres();
        }
        // Mechanical puncture only when a collision actually names an existing physical wheel
        // collider. No nearest-body-corner inference. Ray-only cars have a separately
        // declared strut-landing approximation; no nail/sidewall shape is inferred.
        void ObservePhysicalTyreCollision(Collision collision)
        {
            if(!PhysicalModelActive||collision.contactCount==0)return;
            double impulsePerContact=collision.impulse.magnitude/collision.contactCount;
            int seen=0;
            for(int n=0;n<collision.contactCount;n++)
            {
                var cp=collision.GetContact(n);if(!cp.thisCollider)continue;
                string name=cp.thisCollider.name;int wheel=-1;
                for(int i=0;i<4;i++)if(name=="Off-road tyre contact "+i||name=="Race wheel collision"+i){wheel=i;break;}
                if(wheel<0||(seen&(1<<wheel))!=0)continue;seen|=1<<wheel;
                double normalSpeed=Math.Abs(Vector3.Dot(collision.relativeVelocity,cp.normal));
                double effectiveMass=Body.mass*.25;if(collision.rigidbody&&!collision.rigidbody.isKinematic)effectiveMass=1/(1/effectiveMass+1/collision.rigidbody.mass);
                double energy=Math.Min(.5*effectiveMass*normalSpeed*normalSpeed,.5*impulsePerContact*normalSpeed);
                if(normalSpeed>=3.5&&energy>2500*Math.Max(.25,StructuralStrength))
                {
                    var benchmarkBefore=!physicalState.tyres[wheel].punctured?BenchmarkDamageRepair.CaptureBeforeMutation(this):null;
                    physicalState.tyres[wheel].punctured=true;
                    if(benchmarkBefore!=null)BenchmarkDamageRepair.CompleteMutation(this,"actual-wheel-collision-puncture",benchmarkBefore,new Newtonsoft.Json.Linq.JObject{["wheel"]=wheel,["collider"]=cp.thisCollider.name,["otherCollider"]=collision.collider.name,["normalSpeedMps"]=normalSpeed,["attributedEnergyJ"]=energy,["point"]=new Newtonsoft.Json.Linq.JArray(cp.point.x,cp.point.y,cp.point.z),["normal"]=new Newtonsoft.Json.Linq.JArray(cp.normal.x,cp.normal.y,cp.normal.z)});
                }
            }
        }
        void ResetPhysicalMotion()
        {ResetPhysicalTyreLanding();if(PhysicalModelActive&&physicalConfig.MechanicalDefinition!="brook-compatible-legacy-envelope")physicalMotion.EngineOmega=physicalConfig.IdleRpm*Math.PI/30;for(int i=0;i<4;i++){physicalMotion.Omega[i]=0;physicalMotion.BrakePressure[i]=1;physicalMotion.AbsValve[i]=default(Core.PhysicalAbsValveState);PhysicalWheelOmega[i]=0;PhysicalBrakePressure[i]=0;PhysicalServiceBrakeTorqueNm[i]=0;PhysicalMeanContactCapacityN[i]=0;PhysicalABSIntervening[i]=false;}physicalMotion.Throttle=0;physicalMotion.ShiftRemaining=0;physicalMotion.Gear=physicalMotion.PendingGear=1;physicalMotion.AutomaticShift=default(Core.PhysicalAutomaticShiftState);physicalMotion.EngineRunning=true;ResetPhysicalShiftObservation();}
    }
}
