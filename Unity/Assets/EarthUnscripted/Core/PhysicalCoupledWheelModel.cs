using System;
using System.Globalization;
namespace EarthUnscripted.Core
{
    public sealed class PhysicalPowertrainConfig
    {
        public const string Definition="coupled-wheels8-pressure-brake-failure";
        public readonly double Radius,EngineInertia=.24,WheelInertia=1.4,FinalDrive,TorqueScale,FrontShare,ReferenceLoadN;
        public readonly double IdleRpm=850,LimiterRpm=6500,UpshiftRpm=5400,DownshiftRpm=1700,DownshiftCeilingRpm=4800,ClutchCapacityNm=260,BrakeForcePerUnitNewtons=34000;
        readonly PhysicalVehicleDefinition vehicleDefinition;
        public int GearCount=>Ratios.Length;
        public double ShiftOpenSeconds=>Formula3Reference.IsDefinition(vehicleDefinition)?.080:.24;
        public double ShiftRecoverySeconds=>Formula3Reference.IsDefinition(vehicleDefinition)?.080:.18;
        public double ShiftTrackingSeconds=>Formula3Reference.IsDefinition(vehicleDefinition)?.040:.08;
        public PhysicalAbsControlDescriptor AbsControl=>new PhysicalAbsControlDescriptor(AbsEnabled);
        public float BaseAeroForceCoefficient=>vehicleDefinition?.AeroForceCoefficient??PhysicalAerodynamics.LegacyCoefficient;
        public double[] CurveRpmPoints=>vehicleDefinition?.RpmBreakpoints()??(double[])CurveRpm.Clone();
        public string MechanicalDefinition=>vehicleDefinition?.Id??"brook-compatible-legacy-envelope";
        public PhysicalTorqueConvention TorqueConvention=>vehicleDefinition?.TorqueConvention??PhysicalTorqueConvention.GrossCombustion;
        public string MechanicalQualification=>vehicleDefinition?.Qualification??"Brook shared model assumptions; other unidentified imports retain legacy scaled assumptions";
        static readonly double[] CurveRpm={0,850,1500,3000,4500,5500,6500,13000},CurveTorque={0,95,135,180,190,175,130,0};
        public readonly double[] Ratios;public readonly int TyreLevel,DifferentialLevel;public readonly double DifferentialSetting;
        public readonly string Identity;
        public readonly bool AbsEnabled;public readonly double FixedFrontBrakeBias;
        public PhysicalPowertrainConfig(int model,double radius,double basePower,int engineLevel,int gearingLevel,int tyreLevel,int differentialLevel,double frontShare,double raceFinalDrive=1,double differentialSetting=.45,double nominalMassKg=1350,bool? absHardware=null,double? fixedFrontBrakeBias=null,PhysicalVehicleDefinition definition=null)
        {
            if(radius<.1||radius>1||double.IsNaN(radius)||basePower<=0||basePower>10||engineLevel<0||engineLevel>3||gearingLevel<0||gearingLevel>3||tyreLevel<0||tyreLevel>3||differentialLevel<0||differentialLevel>3||frontShare<0||frontShare>1)throw new ArgumentOutOfRangeException("physical powertrain configuration");
            if(double.IsNaN(basePower)||double.IsInfinity(basePower)||double.IsNaN(frontShare)||double.IsInfinity(frontShare)||nominalMassKg<500||nominalMassKg>5000||double.IsNaN(nominalMassKg)||double.IsInfinity(nominalMassKg)||double.IsNaN(raceFinalDrive)||raceFinalDrive<.8||raceFinalDrive>1.2||double.IsNaN(differentialSetting)||differentialSetting<0||differentialSetting>1)throw new ArgumentOutOfRangeException("physical powertrain finite bounds");
            vehicleDefinition=definition??PhysicalVehicleDefinitions.ForModel(model);
            // Spec category: paid road-car levels cannot create an upgraded F3 engine or tyres.
            if(Formula3Reference.IsDefinition(vehicleDefinition)){engineLevel=gearingLevel=tyreLevel=0;differentialLevel=2;}
            // Brook and unknown packs keep the exact legacy path; other admitted definitions declare hardware.
            if(vehicleDefinition!=null){EngineInertia=vehicleDefinition.EngineInertia;WheelInertia=vehicleDefinition.WheelInertia;IdleRpm=vehicleDefinition.IdleRpm;LimiterRpm=vehicleDefinition.LimiterRpm;UpshiftRpm=vehicleDefinition.UpshiftRpm;DownshiftRpm=vehicleDefinition.DownshiftRpm;DownshiftCeilingRpm=vehicleDefinition.DownshiftCeilingRpm;ClutchCapacityNm=vehicleDefinition.ClutchCapacityNm;BrakeForcePerUnitNewtons=vehicleDefinition.BrakeForcePerUnitNewtons;}
            // Declared fictional factory hardware: built-in road cars only. Unknown imports keep legacy bias/no ABS.
            AbsEnabled=absHardware??(vehicleDefinition?.AbsEnabled??(model>=0&&model<=2));FixedFrontBrakeBias=fixedFrontBrakeBias??(vehicleDefinition?.FrontBrakeBias??(model>=0&&model<=2?.65:.5));
            if(double.IsNaN(FixedFrontBrakeBias)||double.IsInfinity(FixedFrontBrakeBias)||FixedFrontBrakeBias<.3||FixedFrontBrakeBias>.8)throw new ArgumentOutOfRangeException(nameof(fixedFrontBrakeBias));
            ReferenceLoadN=nominalMassKg*9.81/4;Radius=radius;TorqueScale=(vehicleDefinition==null?basePower:vehicleDefinition.LegacyPowerFactorReference>0?basePower/vehicleDefinition.LegacyPowerFactorReference:1)*(1+.13*engineLevel);TyreLevel=tyreLevel;DifferentialLevel=differentialLevel;FrontShare=vehicleDefinition?.FrontShare??frontShare;DifferentialSetting=differentialSetting;
            Ratios=gearingLevel==0?new[]{3.5,2.1,1.45,1.08,.84}:new[]{3.3,2.15,1.55,1.18,.92};
            FinalDrive=(vehicleDefinition==null?(gearingLevel==0?3.9:gearingLevel==1?4.1:gearingLevel==2?3.9:3.75):vehicleDefinition.FinalDrive(gearingLevel))*(ImportedVehicleCatalogue.IsRacing(model)?raceFinalDrive:1);
            if(vehicleDefinition!=null)Ratios=vehicleDefinition.Ratios(gearingLevel);
            Identity=Definition+"|model"+model+"|"+string.Join("|",new[]{radius,basePower,engineLevel,gearingLevel,tyreLevel,differentialLevel,frontShare,raceFinalDrive,differentialSetting,AbsEnabled?1:0,FixedFrontBrakeBias}.AsInvariant());
            if(vehicleDefinition!=null)Identity+="|"+PhysicalVehicleDefinitions.Recipe+"|"+vehicleDefinition.Identity;
        }
        public double Ratio(int gear)=>gear==0?0:gear<0?-3.3*FinalDrive:Ratios[Math.Max(0,Math.Min(Ratios.Length-1,gear-1))]*FinalDrive;
        // Read-only model priors. These expose the same losses/capacity used by
        // Step; they never write rotors, inputs, body state or retained knowledge.
        public const string MotorPriorRecipe="steady-net-crank-clutch-envelope-v1";
        public static double InternalFrictionTorqueNm(double engineOmega)
        {if(double.IsNaN(engineOmega)||double.IsInfinity(engineOmega)||engineOmega<0)throw new ArgumentOutOfRangeException(nameof(engineOmega));return 12+.025*engineOmega;}
        public double NetFullThrottleCrankTorqueNm(double rpm,double damage)
        {
            if(double.IsNaN(rpm)||double.IsInfinity(rpm)||rpm<0||double.IsNaN(damage)||double.IsInfinity(damage))throw new ArgumentOutOfRangeException("motor prior input");
            if(rpm>=LimiterRpm)return 0;
            double damagedGross=TorqueNm(rpm)*(1-Math.Max(0,Math.Min(100,damage))*.005);
            return Math.Max(0,damagedGross-InternalFrictionTorqueNm(rpm*Math.PI/30));
        }
        // Feasible steady fully-engaged FORWARD-gear motor envelope in Newtons.
        // Shift/launch transients, tyre slip and chassis rolling/aero resistance
        // are not a second force model and are deliberately not folded in here.
        public double SteadyDriveForceNewtons(double speed,double damage)
        {
            if(double.IsNaN(speed)||double.IsInfinity(speed)||double.IsNaN(damage)||double.IsInfinity(damage))throw new ArgumentOutOfRangeException("motor prior input");
            double best=0;
            for(int gear=1;gear<=GearCount;gear++)
            {
                double ratio=Ratio(gear),rpm=Math.Abs(speed)*ratio/Radius*30/Math.PI;
                if(rpm>=LimiterRpm)continue;
                rpm=Math.Max(IdleRpm,rpm);
                double transmitted=Math.Min(ClutchCapacityNm,NetFullThrottleCrankTorqueNm(rpm,damage));
                best=Math.Max(best,transmitted*ratio*.92/Radius);
            }
            return best;
        }
        public double TorqueNm(double rpm)
        {
            if(vehicleDefinition!=null)
            {
                // Only explicitly declared NET-reference profiles receive friction
                // compensation. Scale the net curve first, then add the SAME
                // internal loss that Step subtracts; do not scale that loss twice.
                if(vehicleDefinition.TorqueConvention==PhysicalTorqueConvention.NetCrankReference)
                {
                    if(double.IsNaN(rpm)||double.IsInfinity(rpm))throw new ArgumentOutOfRangeException(nameof(rpm));
                    return TorqueScale*vehicleDefinition.TorqueNm(rpm)+(12+.025*Math.Max(0,rpm)*Math.PI/30);
                }
                return TorqueScale*vehicleDefinition.TorqueNm(rpm);
            }
            var r=CurveRpm;var t=CurveTorque;
            rpm=Math.Max(0,Math.Min(13000,rpm));for(int i=1;i<r.Length;i++)if(rpm<=r[i])return TorqueScale*(t[i-1]+(t[i]-t[i-1])*(rpm-r[i-1])/(r[i]-r[i-1]));return 0;
        }
        public double Share(int wheel)=>((wheel%2==1)?FrontShare:1-FrontShare)*.5;
    }
    static class PhysicalFormatting { public static string[] AsInvariant(this double[] v){var a=new string[v.Length];for(int i=0;i<a.Length;i++)a[i]=v[i].ToString("R",CultureInfo.InvariantCulture);return a;} }
    public enum PhysicalAbsValvePhase { Apply,Release,Hold }
    public struct PhysicalAbsValveState {public PhysicalAbsValvePhase Phase;public double PreviousSlip,FilteredSlipRate;public bool HasIntervened,HavePreviousSlip;}
    public sealed class PhysicalWheelMotion
    {
        public double EngineOmega=850*Math.PI/30,Throttle,ShiftRemaining;
        public int Gear=1,PendingGear=1;
        public PhysicalAutomaticShiftState AutomaticShift;
        public PhysicalAutomaticChoiceState AutomaticChoice;
        public bool EngineRunning=true;
        // BrakePressure is the retained ABS pressure scale; master pedal pressure passes through at scale1.
        public readonly double[] Omega=new double[4],BrakePressure={1,1,1,1};
        public readonly PhysicalAbsValveState[] AbsValve=new PhysicalAbsValveState[4];
        public PhysicalWheelMotion Clone(){var c=new PhysicalWheelMotion{EngineOmega=EngineOmega,Throttle=Throttle,ShiftRemaining=ShiftRemaining,Gear=Gear,PendingGear=PendingGear,AutomaticShift=AutomaticShift,AutomaticChoice=AutomaticChoice,EngineRunning=EngineRunning};Array.Copy(Omega,c.Omega,4);Array.Copy(BrakePressure,c.BrakePressure,4);Array.Copy(AbsValve,c.AbsValve,4);return c;}
    }
    public struct PhysicalWheelContact
    {
        public bool Grounded,Paved,HasWeather;
        public double Wet,Ice,Frost,Snow,Radius;
        public double NormalLoad,LongitudinalSpeed,LateralSpeed,BodyCornerMass,ExternalGrip;
        public double ObstacleLimit,ObstacleSpeed; // Actual qualified contact's tangent; zero means absent.
    }
    public sealed class PhysicalWheelStep
    {
        public readonly double[] LongitudinalForce=new double[4],LateralForce=new double[4],ObstacleForce=new double[4],SlipRatio=new double[4],Mu=new double[4],SlipHeatJ=new double[4];
        public readonly double[] ServiceBrakeTorqueNm=new double[4],BrakePressure=new double[4],MeanContactCapacityN=new double[4];
        public readonly bool[] AbsIntervening=new bool[4];
        internal readonly double[] WorkLong=new double[4],WorkLat=new double[4];
        public double CombustionWorkJ,EngineDragLossJ,ClutchHeatJ,TransmissionLossJ,DifferentialLossJ,BrakeHeatJ,RollingHeatJ;
        public double EngineTorqueNm,ClutchTorqueNm,ShaftTorqueNm;
        public readonly PhysicalClutchCouplingEvidence ClutchEvidence=new PhysicalClutchCouplingEvidence();
        public bool ShiftStarted,Limiter;
        public double AutomaticBlipThrottle,CombustionThrottleCommand,EffectiveClutchEngagement;
        public bool AutomaticShiftObserved,AutomaticSyncHolding,AutomaticShiftFailed,AutomaticIdleLaunchShift,RequestedShiftAssistEnabled,LaunchClutchAssistEnabled;
        public double AutomaticShiftTargetRpm,AutomaticShiftErrorRpm,AutomaticShiftElapsedSeconds,AutomaticShiftMatchingSeconds,AutomaticShiftRecoverySeconds;
        public int AutomaticShiftFromGear,AutomaticShiftToGear;
        public PhysicalAutomaticShiftPhase AutomaticShiftPhase;
        public bool RawManualMode,ManualGearRequestRefused,EngineRunning,EngineStalled,EngineStallOccurred,StarterActive;
        public int ManualRequestedGear;
        public PhysicalManualGearRefusal ManualGearRefusalReason;
        public double StarterTorqueNm,StarterWorkJ;
        public void Clear(){ClutchEvidence.Clear();Array.Clear(MeanContactCapacityN,0,4);Array.Clear(ServiceBrakeTorqueNm,0,4);Array.Clear(BrakePressure,0,4);Array.Clear(AbsIntervening,0,4);Array.Clear(LongitudinalForce,0,4);Array.Clear(LateralForce,0,4);Array.Clear(ObstacleForce,0,4);Array.Clear(SlipHeatJ,0,4);CombustionWorkJ=EngineDragLossJ=ClutchHeatJ=TransmissionLossJ=DifferentialLossJ=BrakeHeatJ=RollingHeatJ=EngineTorqueNm=ClutchTorqueNm=ShaftTorqueNm=0;ShiftStarted=Limiter=false;AutomaticBlipThrottle=CombustionThrottleCommand=EffectiveClutchEngagement=0;AutomaticShiftObserved=AutomaticSyncHolding=AutomaticShiftFailed=AutomaticIdleLaunchShift=RequestedShiftAssistEnabled=LaunchClutchAssistEnabled=false;AutomaticShiftTargetRpm=AutomaticShiftErrorRpm=AutomaticShiftElapsedSeconds=AutomaticShiftMatchingSeconds=AutomaticShiftRecoverySeconds=0;AutomaticShiftFromGear=AutomaticShiftToGear=0;AutomaticShiftPhase=PhysicalAutomaticShiftPhase.None;RawManualMode=ManualGearRequestRefused=EngineRunning=EngineStalled=EngineStallOccurred=StarterActive=false;ManualRequestedGear=0;ManualGearRefusalReason=PhysicalManualGearRefusal.None;StarterTorqueNm=StarterWorkJ=0;}
    }
    // Stable dissipative impulse coupling, not a measured tyre curve / full structural solver.
    public static class PhysicalCoupledWheelModel
    {
        static double Clamp(double x,double a,double b)=>Math.Max(a,Math.Min(b,x));
        static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        // Simplified hydraulic modulator, not a measured Bosch calibration. Vehicle reference uses
        // the actual ground-relative contact speed (ideal reference estimator); no tyre forces are read.
        public static double UpdateAbsPressure(double previous,double request,double omega,double radius,double groundSpeed,bool grounded,double h,ref PhysicalAbsValveState valve,out bool intervening)
        {
            if(!Finite(previous)||!Finite(request)||!Finite(omega)||!Finite(radius)||!Finite(groundSpeed)||!Finite(h)||!Finite(valve.PreviousSlip)||!Finite(valve.FilteredSlipRate)||(int)valve.Phase<0||(int)valve.Phase>2)throw new ArgumentOutOfRangeException("ABS input");
            if(h<=0||h>.01||radius<=0)throw new ArgumentOutOfRangeException("ABS timestep/radius");
            previous=Clamp(previous,0,1);request=Clamp(request,0,1);intervening=false;
            // Below3m/s conventional hydraulic braking returns; ABS cannot prevent a final low-speed lock.
            if(Math.Abs(groundSpeed)<PhysicalAbsControlDescriptor.MinimumGroundSpeedMps||request==0){valve=default(PhysicalAbsValveState);return 1;}
            double brakingSlip=(Math.Abs(groundSpeed)-omega*radius*Math.Sign(groundSpeed))/Math.Max(PhysicalAbsControlDescriptor.MinimumGroundSpeedMps,Math.Abs(groundSpeed));
            double rate;
            if(!grounded)
            {rate=-50;valve=default(PhysicalAbsValveState);}
            else
            {
                double derivative=valve.HavePreviousSlip?(brakingSlip-valve.PreviousSlip)/h:0;
                valve.FilteredSlipRate+=(derivative-valve.FilteredSlipRate)*(1-Math.Exp(-h/.01));
                // Pressure integration, with wheel-slip-rate damping. This is a fictional controller,
                // not manufacturer's calibration. Valve rate limits remain physical actuator bounds.
                rate=Clamp(40*(PhysicalAbsControlDescriptor.NormalTargetSlip-brakingSlip)-.15*valve.FilteredSlipRate,-50,4);
                // An abrupt pedal step can decelerate the rotor before the10ms damping estimate
                // catches up. A fast valve dump uses observed lock slip/rate, never known mu/load.
                // The150/s emergency release rate is a declared hydraulic-hardware assumption.
                if((brakingSlip>PhysicalAbsControlDescriptor.EmergencyReleaseSlip&&derivative>=0)||(brakingSlip>PhysicalAbsControlDescriptor.RapidReleaseSlip&&derivative>PhysicalAbsControlDescriptor.RapidReleaseSlipRate))rate=-150;
                if(brakingSlip>PhysicalAbsControlDescriptor.NormalTargetSlip||rate< -PhysicalAbsControlDescriptor.ValveRateDeadband)valve.HasIntervened=true;
            }
            valve.PreviousSlip=brakingSlip;valve.HavePreviousSlip=grounded&&request>0;
            valve.Phase=rate< -PhysicalAbsControlDescriptor.ValveRateDeadband?PhysicalAbsValvePhase.Release:rate>PhysicalAbsControlDescriptor.ValveRateDeadband?PhysicalAbsValvePhase.Apply:PhysicalAbsValvePhase.Hold;
            double pressure=Clamp(previous+rate*h,0,1);
            intervening=grounded&&request>0&&valve.HasIntervened&&pressure<1-PhysicalAbsControlDescriptor.InterventionPressureReserve;
            return pressure;
        }
        // Ideal finite-capacity Coulomb clutch at this coupling substep. Applying J
        // changes relative shaft speed by -J*inverseInertia. When the exact locking
        // impulse fits the available friction impulse, both sides lock; otherwise
        // friction saturates and opposes slip. Equal static/kinetic capacity is a
        // declared hardware simplification, not a measured friction-plate curve.
        // There is no viscous relaxation term and no torque outside capacity.
        public static double ClutchImpulse(double relativeOmega,double inverseInertia,double capacityNm,double h)
        {
            if(!Finite(relativeOmega)||!Finite(inverseInertia)||!Finite(capacityNm)||!Finite(h)||inverseInertia<=0||capacityNm<0||h<=0||h>.1)throw new ArgumentOutOfRangeException("clutch impulse input");
            double limit=capacityNm*h;
            return Clamp(relativeOmega/inverseInertia,-limit,limit);
        }
        public static double ServiceBrakeDemandNm(int wheel,double request,double brakeFactor,double frontBias,double radius)
        {
            if(wheel<0||wheel>3||double.IsNaN(request)||double.IsInfinity(request)||request<0||request>1||double.IsNaN(brakeFactor)||double.IsInfinity(brakeFactor)||brakeFactor<0||brakeFactor>10||double.IsNaN(frontBias)||double.IsInfinity(frontBias)||frontBias<0||frontBias>1||double.IsNaN(radius)||double.IsInfinity(radius)||radius<=0)throw new ArgumentOutOfRangeException("service brake demand");
            return request*8500*brakeFactor*(wheel%2==1?frontBias:1-frontBias)*2*radius;
        }
        public static void Step(PhysicalPowertrainConfig c,PhysicalWheelMotion s,PhysicalVehicleState tyres,PhysicalWheelContact[] contacts,PhysicalWheelStep result,double dt,double signedPower,double brake,double handbrake,double brakeFactor,double frontBias,double wet,double ice,double frost,double snow,double ambient,double damage,double differentialSetting=-1,bool automatic=true,int? requestedGear=null,double clutchEngagement=1,bool assistRequestedShifts=false,bool launchClutchAssist=true,bool startRequested=false,PhysicalAutomaticDemand shiftDemand=default(PhysicalAutomaticDemand),double engineAvailability=1)
        {
            if(c==null||s==null||tyres==null||contacts==null||contacts.Length!=4||dt<=0||dt>.1||double.IsNaN(dt))throw new ArgumentOutOfRangeException("wheel solver input");
            if(requestedGear.HasValue&&(requestedGear.Value< -1||requestedGear.Value>c.GearCount))throw new ArgumentOutOfRangeException(nameof(requestedGear));
            foreach(double value in new[]{signedPower,brake,handbrake,brakeFactor,frontBias,wet,ice,frost,snow,ambient,damage,clutchEngagement})if(double.IsNaN(value)||double.IsInfinity(value))throw new ArgumentOutOfRangeException("nonfinite solver input");
            if(double.IsNaN(engineAvailability)||double.IsInfinity(engineAvailability)||engineAvailability<0||engineAvailability>1)throw new ArgumentOutOfRangeException(nameof(engineAvailability));
            result.Clear();result.RequestedShiftAssistEnabled=assistRequestedShifts;result.LaunchClutchAssistEnabled=launchClutchAssist;signedPower=Clamp(signedPower,-1,1);brake=Clamp(brake,0,1);handbrake=Clamp(handbrake,0,1);
            double meanSpeed=0;for(int i=0;i<4;i++)meanSpeed+=contacts[i].LongitudinalSpeed*c.Share(i);
            int desired=requestedGear??(Math.Abs(signedPower)<.01?s.Gear:signedPower<0?-1:s.Gear<1?1:s.Gear);
            double rpm=s.EngineOmega*30/Math.PI;
            bool rawManual=!automatic&&!assistRequestedShifts&&!launchClutchAssist;
            if(rawManual){PhysicalAutomaticShiftCoordinator.Cancel(s);s.ShiftRemaining=0;s.PendingGear=s.Gear;if(!requestedGear.HasValue)desired=s.Gear;}
            bool automaticSelection=automatic&&!requestedGear.HasValue&&clutchEngagement>=.999;
            bool shiftAssistanceAllowed=(automaticSelection||assistRequestedShifts)&&clutchEngagement>=.999&&(!requestedGear.HasValue||requestedGear.Value>0);
            if(!shiftAssistanceAllowed)PhysicalAutomaticShiftCoordinator.Cancel(s);
            if(automaticSelection)
            {
                bool supportedStop=true;
                for(int i=0;i<4;i++)supportedStop&=contacts[i].Grounded&&Math.Abs(contacts[i].LongitudinalSpeed)<.15&&Math.Abs(contacts[i].LateralSpeed)<.15;
                PhysicalAutomaticShiftCoordinator.RearmAtSupportedStop(c,s,supportedStop);
            }
            if(automaticSelection&&s.Gear>0&&desired==s.Gear&&s.ShiftRemaining<=0&&!s.AutomaticShift.Active)desired=shiftDemand.Known?PhysicalAutomaticGearChoice.Select(c,s,meanSpeed,shiftDemand,dt,damage):PhysicalAutomaticShiftCoordinator.Select(c,s,meanSpeed,c.UpshiftRpm,c.DownshiftRpm,c.DownshiftCeilingRpm);
            bool directionSafe=desired==0||Math.Abs(meanSpeed)<.5||Math.Sign(desired)==Math.Sign(meanSpeed);
            result.RawManualMode=rawManual;result.ManualRequestedGear=requestedGear??s.Gear;
            // Existing over-rev protection also observes actual destination shaft speed.
            // A collapsed or spinning driven tyre can exceed the nominal road-speed estimate.
            if(rawManual&&desired!=s.Gear)
            {
                var refusal=PhysicalManualGearRefusal.None;
                if(desired!=0&&clutchEngagement>PhysicalManualEngineControl.ClutchStartThreshold)refusal=PhysicalManualGearRefusal.ClutchEngaged;
                else if(!directionSafe)refusal=PhysicalManualGearRefusal.Direction;
                else if(Math.Abs(meanSpeed*c.Ratio(desired)/c.Radius)>=c.LimiterRpm*Math.PI/30||Math.Abs(PhysicalAutomaticShiftCoordinator.ShaftOmega(c,s,desired))>=c.LimiterRpm*Math.PI/30)refusal=PhysicalManualGearRefusal.OverRev;
                if(refusal==PhysicalManualGearRefusal.None){s.Gear=s.PendingGear=desired;result.ShiftStarted=true;}
                else{result.ManualGearRequestRefused=true;result.ManualGearRefusalReason=refusal;desired=s.Gear;}
                directionSafe=desired==0||Math.Abs(meanSpeed)<.5||Math.Sign(desired)==Math.Sign(meanSpeed);
            }
            if(!rawManual&&s.ShiftRemaining<=0&&!s.AutomaticShift.Active&&(!shiftAssistanceAllowed||!s.AutomaticShift.Failed)&&desired!=s.Gear&&directionSafe&&Math.Abs(meanSpeed*c.Ratio(desired)/c.Radius)<c.LimiterRpm*Math.PI/30&&Math.Abs(PhysicalAutomaticShiftCoordinator.ShaftOmega(c,s,desired))<c.LimiterRpm*Math.PI/30){PhysicalAutomaticShiftCoordinator.Begin(s,desired,shiftAssistanceAllowed);s.PendingGear=desired;s.ShiftRemaining=c.ShiftOpenSeconds;result.ShiftStarted=true;}
            int n=(int)Math.Ceiling(dt/.001);double h=dt/n;
            double[] vx=result.WorkLong,vy=result.WorkLat;for(int i=0;i<4;i++){vx[i]=contacts[i].LongitudinalSpeed;vy[i]=contacts[i].LateralSpeed;}
            for(int sub=0;sub<n;sub++)
            {
                bool automaticShiftSubstep=PhysicalAutomaticShiftCoordinator.Advance(c,s,h,meanSpeed);
                bool shifting=automaticShiftSubstep||s.ShiftRemaining>0;if(!automaticShiftSubstep&&shifting){s.ShiftRemaining=Math.Max(0,s.ShiftRemaining-h);if(s.ShiftRemaining<1e-10){s.ShiftRemaining=0;s.Gear=s.PendingGear;}}
                // Direction admission governs a CHANGE of gear, not torque in an
                // already-selected gear during rollback. Never accelerate an
                // assisted wrong gear while a direction change is refused.
                bool actualGearIntentSafe=rawManual||s.Gear==0||Math.Abs(signedPower)<.01||Math.Sign(signedPower)==Math.Sign(s.Gear);
                double command=actualGearIntentSafe?Math.Abs(signedPower):0;
                s.Throttle+=(command-s.Throttle)*(1-Math.Exp(-h/.12));
                rpm=s.EngineOmega*30/Math.PI;bool limiter=rpm>=c.LimiterRpm;result.Limiter|=limiter;
                bool wasRunning=s.EngineRunning;
                if(rawManual&&s.EngineRunning&&rpm<PhysicalManualEngineControl.StallRpm)s.EngineRunning=false;
                if(!s.EngineRunning&&rpm>=PhysicalManualEngineControl.IgnitionRpm)s.EngineRunning=true;
                result.EngineStallOccurred|=wasRunning&&!s.EngineRunning;
                double starter=startRequested&&!s.EngineRunning&&clutchEngagement<=PhysicalManualEngineControl.ClutchStartThreshold?PhysicalManualEngineControl.StarterTorqueNm:0;
                result.StarterActive|=starter>0;result.StarterTorqueNm+=starter*h/dt;
                double friction=PhysicalPowertrainConfig.InternalFrictionTorqueNm(s.EngineOmega);
                double idle=Clamp((c.IdleRpm*Math.PI/30-s.EngineOmega)*2+friction,0,100)*c.TorqueScale;
                double blip=PhysicalAutomaticShiftCoordinator.BlipThrottle(c,s,damage);
                double torque=!s.EngineRunning||limiter?0:shifting?(s.AutomaticShift.Active&&s.AutomaticShift.Downshift?blip*c.TorqueNm(rpm):0):Math.Max(s.Throttle*c.TorqueNm(rpm),rpm<c.IdleRpm+50?idle:0);
                result.AutomaticBlipThrottle+=blip*h/dt;result.CombustionThrottleCommand+=(!s.EngineRunning||limiter?0:shifting?blip:s.Throttle)*h/dt;
                result.AutomaticShiftObserved|=automaticShiftSubstep;result.AutomaticSyncHolding|=s.AutomaticShift.Active&&s.AutomaticShift.Downshift&&s.ShiftRemaining<=0;result.AutomaticShiftFailed|=s.AutomaticShift.Failed;result.AutomaticIdleLaunchShift|=s.AutomaticShift.LaunchShift;
                torque*=1-Clamp(damage,0,100)*.005;
                torque*=engineAvailability;
                double net=torque+starter-friction,stoppingNet=-s.EngineOmega*c.EngineInertia/h;
                bool frictionStops=net<=stoppingNet;net=Math.Max(net,stoppingNet);
                double e0=s.EngineOmega;
                // The dissipative stopping impulse exhausts the available engine angular momentum.
                // Represent that physical endpoint exactly; the multiply/divide round-trip can
                // otherwise leave a tiny negative speed before the next strict state check.
                if(frictionStops)s.EngineOmega=0;else s.EngineOmega+=net*h/c.EngineInertia;
                double emid=(e0+s.EngineOmega)*.5;
                double combustionWork=torque*emid*h,starterWork=starter*emid*h;
                result.CombustionWorkJ+=combustionWork;result.StarterWorkJ+=starterWork;
                // At the stopped endpoint drag absorbs actual input work plus the remaining KE.
                // Every non-stopping operation retains its original expression/order.
                result.EngineDragLossJ+=frictionStops?combustionWork+starterWork+.5*c.EngineInertia*e0*e0:(torque+starter-net)*emid*h;result.EngineTorqueNm+=torque*h/dt;
                double ratio=c.Ratio(s.Gear),shaft=0,inverseWheel=0;for(int i=0;i<4;i++){shaft+=s.Omega[i]*c.Share(i)*ratio;inverseWheel+=Math.Pow(c.Share(i)*ratio,2)/c.WheelInertia;}
                double engage=Clamp(clutchEngagement,0,1)*(launchClutchAssist?PhysicalAutomaticShiftCoordinator.LaunchClutchEngagement(c,s,shaft):1);
                if(shifting||ratio==0||!actualGearIntentSafe)engage=0;
                engage*=PhysicalAutomaticShiftCoordinator.ReengagementScale(s);result.EffectiveClutchEngagement+=engage*h/dt;
                double slip=s.EngineOmega-shaft;
                // Coupled clutch impulse sees engine AND every driven wheel's inertia.
                // Mechanical efficiency is represented by a dissipative shaft drag AFTER ideal coupling.
                double inverse=1/c.EngineInertia+inverseWheel;
                // EY readonly QA observation before the current coupling; disabled by default.
                double eyEngineBefore=s.EngineOmega,eyHeatBefore=result.ClutchHeatJ;
                double impulse=ClutchImpulse(slip,inverse,c.ClutchCapacityNm*engage,h);
                // Opposed wheel rotation can absorb all engine momentum. The
                // declared nonnegative engine rotor stops exactly at zero;
                // capacity and the same passive work/heat law remain bounded.
                double availableEngineMomentum=s.EngineOmega*c.EngineInertia;
                bool engineStoppedByClutch=impulse>=availableEngineMomentum;
                if(engineStoppedByClutch)impulse=availableEngineMomentum;
                if(engineStoppedByClutch)s.EngineOmega=0;else s.EngineOmega-=impulse/c.EngineInertia;
                for(int i=0;i<4;i++)s.Omega[i]+=impulse*ratio*c.Share(i)/c.WheelInertia;
                result.ClutchHeatJ+=Math.Max(0,impulse*slip-.5*inverse*impulse*impulse);
                result.ClutchTorqueNm+=impulse/dt;result.ShaftTorqueNm+=impulse*ratio/dt;
                if(result.ClutchEvidence.Enabled)
                {
                    double eyShaftAfter=0;for(int eyWheel=0;eyWheel<4;eyWheel++)eyShaftAfter+=s.Omega[eyWheel]*c.Share(eyWheel)*ratio;
                    result.ClutchEvidence.Record(h,ratio,engage,shifting,limiter,eyEngineBefore,shaft,inverse,c.ClutchCapacityNm*engage,impulse,s.EngineOmega,eyShaftAfter,result.ClutchHeatJ-eyHeatBefore);
                }
                // One 8% shaft torque drag, always opposite actual wheel rotation, never a force multiplier.
                for(int i=0;i<4;i++)
                {
                    double dragJ=Math.Min(Math.Abs(s.Omega[i])*c.WheelInertia,Math.Abs(impulse*ratio*c.Share(i))*.08);
                    double before=s.Omega[i];s.Omega[i]-=Math.Sign(before)*dragJ/c.WheelInertia;
                    result.TransmissionLossJ+=.5*c.WheelInertia*(before*before-s.Omega[i]*s.Omega[i]);
                }
                // Purchased clutch LSD transfers equal/opposite wheel angular momentum and only dissipates energy.
                if(c.DifferentialLevel>0)
                {
                    double setting=differentialSetting<0?c.DifferentialSetting:Clamp(differentialSetting,0,1);
                    double capacity=(20*c.DifferentialLevel+Math.Abs(impulse*ratio/h)*(.05+.15*setting));
                    for(int left=0;left<2;left++)if(c.Share(left)>0)
                    {int right=left+2;double delta=s.Omega[left]-s.Omega[right];double j=Clamp(delta*c.WheelInertia*.5,-capacity*h,capacity*h);s.Omega[left]-=j/c.WheelInertia;s.Omega[right]+=j/c.WheelInertia;result.DifferentialLossJ+=Math.Max(0,j*delta-j*j/c.WheelInertia);}
                }
                for(int i=0;i<4;i++)
                {
                    var p=contacts[i];var tyre=tyres.tyres[i];double radius=p.Radius>.05?p.Radius:c.Radius;
                    double localWet=p.HasWeather?p.Wet:wet,localIce=p.HasWeather?p.Ice:ice,localFrost=p.HasWeather?p.Frost:frost,localSnow=p.HasWeather?p.Snow:snow;
                    bool abs=false;
                    s.BrakePressure[i]=c.AbsEnabled?UpdateAbsPressure(s.BrakePressure[i],brake,s.Omega[i],radius,vx[i],p.Grounded&&p.NormalLoad>1,h,ref s.AbsValve[i],out abs):1;
                    result.AbsIntervening[i]|=abs;result.BrakePressure[i]=brake*s.BrakePressure[i];
                    double service=ServiceBrakeDemandNm(i,brake*s.BrakePressure[i],brakeFactor*(c.BrakeForcePerUnitNewtons/34000),frontBias,c.Radius);
                    result.ServiceBrakeTorqueNm[i]+=service*h/dt;
                    // Caliper/disc and parking hardware stay fixed when a tyre collapses.
                    // Dynamic contact radius still owns ABS, slip and ground-force conversion.
                    double parking=i%2==0?handbrake*13000*c.Radius:0;
                    double brakeJ=Math.Min(Math.Abs(s.Omega[i])*c.WheelInertia,(service+parking)*h);
                    double before=s.Omega[i];s.Omega[i]-=Math.Sign(before)*brakeJ/c.WheelInertia;
                    result.BrakeHeatJ+=.5*c.WheelInertia*(before*before-s.Omega[i]*s.Omega[i]);
                    double wheelSlipHeat=0,rollingHeat=0;
                    double mass=Math.Max(20,p.BodyCornerMass),invMass=1/mass;
                    double mu=p.Grounded?PhysicalTyreModel.Friction(tyre,p.NormalLoad,c.ReferenceLoadN,p.Paved,localWet,localIce,localFrost,localSnow,c.TyreLevel,1.05)*Math.Max(0,p.ExternalGrip)*(1-Clamp(damage,0,100)*.002):0;
                    result.Mu[i]=mu;
                    double limit=p.NormalLoad*mu;result.MeanContactCapacityN[i]+=limit*h/dt;
                    // Implicit viscous brush, normalized to local speed; combined circle applied ONCE.
                    double k=12*p.NormalLoad/Math.Max(2,Math.Abs(vx[i]));
                    double relative=s.Omega[i]*radius-vx[i];
                    double fx=p.Grounded?k*relative/(1+h*k*(radius*radius/c.WheelInertia+invMass)):0;
                    double ky=7*mass;double fy=p.Grounded?-ky*vy[i]/(1+h*ky*invMass):0;
                    double magnitude=Math.Sqrt(fx*fx+fy*fy);if(magnitude>limit&&magnitude>0){fx*=limit/magnitude;fy*=limit/magnitude;}
                    double omegaBefore=s.Omega[i],longBefore=vx[i],latBefore=vy[i];
                    s.Omega[i]-=fx*radius*h/c.WheelInertia;vx[i]+=fx*invMass*h;vy[i]+=fy*invMass*h;
                    wheelSlipHeat+=Math.Max(0,fx*((omegaBefore+s.Omega[i])*.5*radius-(longBefore+vx[i])*.5)*h-fy*(latBefore+vy[i])*.5*h);
                    // Rolling resistance is a torque loss, not an extra independent body grip penalty.
                    double rollingTorque=p.Grounded?PhysicalTyreModel.RollingCoefficient(tyre,p.Paved)*p.NormalLoad*radius:0;
                    double rollingJ=Math.Min(Math.Abs(s.Omega[i])*c.WheelInertia,rollingTorque*h);
                    before=s.Omega[i];s.Omega[i]-=Math.Sign(before)*rollingJ/c.WheelInertia;
                    rollingHeat=.5*c.WheelInertia*(before*before-s.Omega[i]*s.Omega[i]);result.RollingHeatJ+=rollingHeat;
                    // Qualified vertical obstacle contact consumes the SAME rotor, after road contact.
                    double obstacle=0;if(p.ObstacleLimit>0)
                    {
                        double oslip=s.Omega[i]*radius-p.ObstacleSpeed;
                        double ko=12000;obstacle=Clamp(ko*oslip/(1+h*ko*(radius*radius/c.WheelInertia+invMass)),-p.ObstacleLimit,p.ObstacleLimit);
                        before=s.Omega[i];s.Omega[i]-=obstacle*radius*h/c.WheelInertia;
                        wheelSlipHeat+=Math.Max(0,obstacle*((before+s.Omega[i])*.5*radius-p.ObstacleSpeed)*h);
                    }
                    result.LongitudinalForce[i]+=fx*h/dt;result.LateralForce[i]+=fy*h/dt;result.ObstacleForce[i]+=obstacle*h/dt;
                    result.SlipHeatJ[i]+=wheelSlipHeat;
                    result.SlipRatio[i]=(s.Omega[i]*radius-vx[i])/Math.Max(2,Math.Abs(vx[i]));
                    PhysicalTyreModel.Advance(tyre,wheelSlipHeat,rollingHeat,h,ambient,vx[i],p.NormalLoad);
                }
            }
            // Last controller observation (before the final substep's engine and
            // coupling updates), not an invented end-step synchronisation test.
            result.EngineRunning=s.EngineRunning;result.EngineStalled=!s.EngineRunning;
            var observedShift=s.AutomaticShift;
            result.AutomaticShiftTargetRpm=observedShift.TargetRpm;result.AutomaticShiftErrorRpm=observedShift.ErrorRpm;
            result.AutomaticShiftElapsedSeconds=observedShift.Elapsed;result.AutomaticShiftMatchingSeconds=observedShift.MatchingSeconds;result.AutomaticShiftRecoverySeconds=observedShift.RecoverySeconds;
            result.AutomaticShiftFromGear=observedShift.FromGear;result.AutomaticShiftToGear=observedShift.ToGear;result.AutomaticShiftPhase=observedShift.Phase;
        }
    }
}
