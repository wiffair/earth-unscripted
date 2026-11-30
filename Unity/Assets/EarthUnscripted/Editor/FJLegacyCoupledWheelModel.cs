using System;
using System.Globalization;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor.FJLegacy
{
    public sealed class PhysicalPowertrainConfig
    {
        public const string Definition="coupled-wheels4-coulomb-clutch";
        public readonly double Radius,EngineInertia=.24,WheelInertia=1.4,IdleRpm=850,LimiterRpm=6500,ClutchCapacityNm=260,FinalDrive,TorqueScale,FrontShare,ReferenceLoadN;
        static readonly double[] CurveRpm={0,850,1500,3000,4500,5500,6500,13000},CurveTorque={0,95,135,180,190,175,130,0};
        public readonly double[] Ratios;public readonly int TyreLevel,DifferentialLevel;public readonly double DifferentialSetting;
        public readonly string Identity;
        public readonly bool AbsEnabled;public readonly double FixedFrontBrakeBias;
        public PhysicalPowertrainConfig(int model,double radius,double basePower,int engineLevel,int gearingLevel,int tyreLevel,int differentialLevel,double frontShare,double raceFinalDrive=1,double differentialSetting=.45,double nominalMassKg=1350,bool? absHardware=null,double? fixedFrontBrakeBias=null)
        {
            if(radius<.1||radius>1||double.IsNaN(radius)||basePower<=0||basePower>10||engineLevel<0||engineLevel>3||gearingLevel<0||gearingLevel>3||tyreLevel<0||tyreLevel>3||differentialLevel<0||differentialLevel>3||frontShare<0||frontShare>1)throw new ArgumentOutOfRangeException("physical powertrain configuration");
            if(double.IsNaN(basePower)||double.IsInfinity(basePower)||double.IsNaN(frontShare)||double.IsInfinity(frontShare)||nominalMassKg<500||nominalMassKg>5000||double.IsNaN(nominalMassKg)||double.IsInfinity(nominalMassKg)||double.IsNaN(raceFinalDrive)||raceFinalDrive<.8||raceFinalDrive>1.2||double.IsNaN(differentialSetting)||differentialSetting<0||differentialSetting>1)throw new ArgumentOutOfRangeException("physical powertrain finite bounds");
            // Declared fictional factory hardware: built-in road cars only. Unknown imports keep legacy bias/no ABS.
            AbsEnabled=absHardware??(model>=0&&model<=2);FixedFrontBrakeBias=fixedFrontBrakeBias??(model>=0&&model<=2?.65:.5);
            if(double.IsNaN(FixedFrontBrakeBias)||double.IsInfinity(FixedFrontBrakeBias)||FixedFrontBrakeBias<.3||FixedFrontBrakeBias>.8)throw new ArgumentOutOfRangeException(nameof(fixedFrontBrakeBias));
            ReferenceLoadN=nominalMassKg*9.81/4;Radius=radius;TorqueScale=basePower*(1+.13*engineLevel);TyreLevel=tyreLevel;DifferentialLevel=differentialLevel;FrontShare=frontShare;DifferentialSetting=differentialSetting;
            Ratios=gearingLevel==0?new[]{3.5,2.1,1.45,1.08,.84}:new[]{3.3,2.15,1.55,1.18,.92};
            FinalDrive=(gearingLevel==0?3.9:gearingLevel==1?4.1:gearingLevel==2?3.9:3.75)*(model==3?raceFinalDrive:1);
            Identity=Definition+"|model"+model+"|"+string.Join("|",new[]{radius,basePower,engineLevel,gearingLevel,tyreLevel,differentialLevel,frontShare,raceFinalDrive,differentialSetting,AbsEnabled?1:0,FixedFrontBrakeBias}.AsInvariant());
        }
        public double Ratio(int gear)=>gear==0?0:gear<0?-3.3*FinalDrive:Ratios[Math.Max(0,Math.Min(4,gear-1))]*FinalDrive;
        // Read-only model priors. These expose the same losses/capacity used by
        // Step; they never write rotors, inputs, body state or retained knowledge.
        public int GearCount=>Ratios.Length;
        public PhysicalAbsControlDescriptor AbsControl=>new PhysicalAbsControlDescriptor(AbsEnabled);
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
        // BrakePressure is the retained ABS pressure scale; master pedal pressure passes through at scale1.
        public readonly double[] Omega=new double[4],BrakePressure={1,1,1,1};
        public readonly PhysicalAbsValveState[] AbsValve=new PhysicalAbsValveState[4];
        public PhysicalWheelMotion Clone(){var c=new PhysicalWheelMotion{EngineOmega=EngineOmega,Throttle=Throttle,ShiftRemaining=ShiftRemaining,Gear=Gear,PendingGear=PendingGear};Array.Copy(Omega,c.Omega,4);Array.Copy(BrakePressure,c.BrakePressure,4);Array.Copy(AbsValve,c.AbsValve,4);return c;}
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
        public bool ShiftStarted,Limiter;
        public void Clear(){Array.Clear(MeanContactCapacityN,0,4);Array.Clear(ServiceBrakeTorqueNm,0,4);Array.Clear(BrakePressure,0,4);Array.Clear(AbsIntervening,0,4);Array.Clear(LongitudinalForce,0,4);Array.Clear(LateralForce,0,4);Array.Clear(ObstacleForce,0,4);Array.Clear(SlipHeatJ,0,4);CombustionWorkJ=EngineDragLossJ=ClutchHeatJ=TransmissionLossJ=DifferentialLossJ=BrakeHeatJ=RollingHeatJ=EngineTorqueNm=ClutchTorqueNm=ShaftTorqueNm=0;ShiftStarted=Limiter=false;}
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
        public static void Step(PhysicalPowertrainConfig c,PhysicalWheelMotion s,PhysicalVehicleState tyres,PhysicalWheelContact[] contacts,PhysicalWheelStep result,double dt,double signedPower,double brake,double handbrake,double brakeFactor,double frontBias,double wet,double ice,double frost,double snow,double ambient,double damage,double differentialSetting=-1,bool automatic=true,int? requestedGear=null,double clutchEngagement=1)
        {
            if(c==null||s==null||tyres==null||contacts==null||contacts.Length!=4||dt<=0||dt>.1||double.IsNaN(dt))throw new ArgumentOutOfRangeException("wheel solver input");
            if(requestedGear.HasValue&&(requestedGear.Value< -1||requestedGear.Value>5))throw new ArgumentOutOfRangeException(nameof(requestedGear));
            foreach(double value in new[]{signedPower,brake,handbrake,brakeFactor,frontBias,wet,ice,frost,snow,ambient,damage,clutchEngagement})if(double.IsNaN(value)||double.IsInfinity(value))throw new ArgumentOutOfRangeException("nonfinite solver input");
            result.Clear();signedPower=Clamp(signedPower,-1,1);brake=Clamp(brake,0,1);handbrake=Clamp(handbrake,0,1);
            double meanSpeed=0;for(int i=0;i<4;i++)meanSpeed+=contacts[i].LongitudinalSpeed*c.Share(i);
            int desired=requestedGear??(Math.Abs(signedPower)<.01?s.Gear:signedPower<0?-1:s.Gear<1?1:s.Gear);
            double rpm=s.EngineOmega*30/Math.PI;
            if(automatic&&!requestedGear.HasValue&&desired>0&&s.ShiftRemaining<=0){if(rpm>5400&&s.Gear<5)desired=s.Gear+1;else if(rpm<1700&&s.Gear>1&&Math.Abs(meanSpeed*c.Ratio(s.Gear-1)/c.Radius)<4800*Math.PI/30)desired=s.Gear-1;}
            bool directionSafe=desired==0||Math.Abs(meanSpeed)<.5||Math.Sign(desired)==Math.Sign(meanSpeed);
            if(s.ShiftRemaining<=0&&desired!=s.Gear&&directionSafe&&Math.Abs(meanSpeed*c.Ratio(desired)/c.Radius)<6500*Math.PI/30){s.PendingGear=desired;s.ShiftRemaining=.24;result.ShiftStarted=true;}
            int n=(int)Math.Ceiling(dt/.001);double h=dt/n;
            double[] vx=result.WorkLong,vy=result.WorkLat;for(int i=0;i<4;i++){vx[i]=contacts[i].LongitudinalSpeed;vy[i]=contacts[i].LateralSpeed;}
            for(int sub=0;sub<n;sub++)
            {
                bool shifting=s.ShiftRemaining>0;if(shifting){s.ShiftRemaining=Math.Max(0,s.ShiftRemaining-h);if(s.ShiftRemaining<1e-10){s.ShiftRemaining=0;s.Gear=s.PendingGear;}}
                double command=Math.Abs(signedPower);if(!directionSafe)command=0;
                s.Throttle+=(command-s.Throttle)*(1-Math.Exp(-h/.12));
                rpm=s.EngineOmega*30/Math.PI;bool limiter=rpm>=6500;result.Limiter|=limiter;
                double friction=PhysicalPowertrainConfig.InternalFrictionTorqueNm(s.EngineOmega);
                double idle=Clamp((850*Math.PI/30-s.EngineOmega)*2+friction,0,100)*c.TorqueScale;
                double torque=limiter||shifting?0:Math.Max(s.Throttle*c.TorqueNm(rpm),rpm<900?idle:0);
                torque*=1-Clamp(damage,0,100)*.005;
                double net=torque-friction;net=Math.Max(net,-s.EngineOmega*c.EngineInertia/h);
                double e0=s.EngineOmega;s.EngineOmega+=net*h/c.EngineInertia;double emid=(e0+s.EngineOmega)*.5;
                result.CombustionWorkJ+=torque*emid*h;result.EngineDragLossJ+=(torque-net)*emid*h;result.EngineTorqueNm+=torque*h/dt;
                double ratio=c.Ratio(s.Gear),shaft=0,inverseWheel=0;for(int i=0;i<4;i++){shaft+=s.Omega[i]*c.Share(i)*ratio;inverseWheel+=Math.Pow(c.Share(i)*ratio,2)/c.WheelInertia;}
                double engage=Clamp(clutchEngagement,0,1)*Clamp((s.EngineOmega*30/Math.PI-(850-300*s.Throttle))/450,0,1);
                if(shifting||ratio==0||shaft<0||!directionSafe)engage=0;
                double slip=s.EngineOmega-shaft;
                // Coupled clutch impulse sees engine AND every driven wheel's inertia.
                // Mechanical efficiency is represented by a dissipative shaft drag AFTER ideal coupling.
                double inverse=1/c.EngineInertia+inverseWheel;
                double impulse=ClutchImpulse(slip,inverse,c.ClutchCapacityNm*engage,h);
                s.EngineOmega-=impulse/c.EngineInertia;
                for(int i=0;i<4;i++)s.Omega[i]+=impulse*ratio*c.Share(i)/c.WheelInertia;
                result.ClutchHeatJ+=Math.Max(0,impulse*slip-.5*inverse*impulse*impulse);
                result.ClutchTorqueNm+=impulse/dt;result.ShaftTorqueNm+=impulse*ratio/dt;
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
                    double service=ServiceBrakeDemandNm(i,brake*s.BrakePressure[i],brakeFactor,frontBias,radius);
                    result.ServiceBrakeTorqueNm[i]+=service*h/dt;
                    double parking=i%2==0?handbrake*13000*radius:0;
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
        }
    }
}
