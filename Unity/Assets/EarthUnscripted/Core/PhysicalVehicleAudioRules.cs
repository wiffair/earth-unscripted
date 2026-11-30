using System;
namespace EarthUnscripted.Core
{
    // Sound-design assumptions for fictional cars and imported proxies, not measured OEM recordings.
    public enum PhysicalEngineVoice { InlineFour, InlineSix, BoxerFour, HighRevFour, AirCooledFour, CrossPlaneV8, RacingV6 }
    public struct PhysicalAudioEngineFrame
    { public float Rpm, CombustionCommand; public bool Running, Starter; public int Gear; }
    public struct PhysicalAudioWheelFrame
    {
        public bool Grounded, Abs; public float NormalLoadN, CapacityN, LongitudinalForceN, LateralForceN;
        public float LongitudinalMps, LateralMps, CircumferentialMps, SignedSlip, BodyLocalLateralMps;
    }
    public struct TyreGripSoundParameters { public float Edge, Slide, Spin, ToneHz; }
    public static class PhysicalVehicleAudioRules
    {
        static float B(float x,float min,float max,float fallback=0)=>float.IsNaN(x)||float.IsInfinity(x)?fallback:Math.Max(min,Math.Min(max,x));
        static float Rise(float x,float a,float b){float t=B((x-a)/(b-a),0,1);return t*t*(3-2*t);}
        public static PhysicalEngineVoice Voice(int model,string layout)
        {
            if(layout=="v6-na")return PhysicalEngineVoice.RacingV6;
            if(layout=="v8-crossplane")return PhysicalEngineVoice.CrossPlaneV8;
            if(layout=="flat4-aircooled")return PhysicalEngineVoice.AirCooledFour;
            return model==1?PhysicalEngineVoice.InlineSix:model==2?PhysicalEngineVoice.BoxerFour:model==3?PhysicalEngineVoice.HighRevFour:PhysicalEngineVoice.InlineFour;
        }
        public static TyreGripSoundParameters Grip(PhysicalAudioWheelFrame w,TyreSoundKind kind,TyreSoundSurface surface,float wet)
        {
            var p=new TyreGripSoundParameters{ToneHz=1250};
            if(!w.Grounded||!Finite(w.NormalLoadN)||w.NormalLoadN<75||!Finite(w.CapacityN)||w.CapacityN<1)return p;
            float v=B(Math.Abs(w.LongitudinalMps),0,150),lateral=B(Math.Abs(w.LateralMps),0,100);
            float rotation=B(Math.Abs(w.CircumferentialMps),0,200),slip=B(w.SignedSlip,-10,10);
            float demand=(float)Math.Sqrt((double)w.LongitudinalForceN*w.LongitudinalForceN+(double)w.LateralForceN*w.LateralForceN);
            if(!Finite(demand))return p;
            float utilisation=B(demand/w.CapacityN,0,1.2f),speed=Rise(Math.Max(v,rotation),1,10);
            float lateralSlide=Rise(lateral,.5f,4),longSlide=Rise(Math.Abs(slip),.10f,.55f)*Rise(v,1,5);
            // Controlled ABS slip is not labelled wheelspin. It may still make a quieter scrub under braking.
            if(w.Abs&&slip<0)longSlide*=.35f;
            float spin=slip>0?Rise(slip,.12f,.8f)*Rise(rotation-v,1,8):0;
            bool hard=surface==TyreSoundSurface.Asphalt||surface==TyreSoundSurface.CleanAsphalt||surface==TyreSoundSurface.RoughAsphalt||surface==TyreSoundSurface.RaceAsphalt||surface==TyreSoundSurface.Concrete;
            float timbre=hard?1:.28f,water=1-.5f*B(wet,0,1),tyre=kind==TyreSoundKind.Slick?1.12f:kind==TyreSoundKind.AllTerrain?.8f:kind==TyreSoundKind.Offroad?.65f:1;
            float slide=Math.Max(lateralSlide,longSlide);
            p.Edge=.013f*Rise(utilisation,.72f,.98f)*speed*(1-.55f*slide)*timbre*water*tyre;
            p.Slide=.055f*slide*speed*timbre*water*tyre;
            p.Spin=.043f*spin*timbre*water*tyre;
            p.ToneHz=B((kind==TyreSoundKind.Slick?1450:kind==TyreSoundKind.Offroad?790:kind==TyreSoundKind.AllTerrain?980:1250)+Math.Min(400,v*6)+lateral*12,650,2400);
            return p;
        }
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
    }
    // Sample-domain synthesis only. No allocations, Unity calls, or writes to driving state.
    public sealed class PhysicalEngineVoiceSynth
    {
        public long FiringEvents {get;private set;}
        double firing,crank,pressure,pipe,dc,intake,chest;int firingIndex,rate;PhysicalEngineVoice previous;
        double decay,pipeStep,dcStep,intakeStep,chestStep;uint random=947651;
        public float Sample(float rpm,float load,PhysicalEngineVoice voice,int sampleRate)
        {
            if(sampleRate<8000||rpm<=0||float.IsNaN(rpm)||float.IsInfinity(rpm))return 0;
            if(rate!=sampleRate||previous!=voice)
            {
                rate=sampleRate;previous=voice;decay=Math.Exp(-(voice==PhysicalEngineVoice.HighRevFour?150:voice==PhysicalEngineVoice.AirCooledFour?85:110)/(double)rate);
                pipeStep=1-Math.Exp(-2*Math.PI*(voice==PhysicalEngineVoice.HighRevFour?1100:voice==PhysicalEngineVoice.RacingV6?1350:voice==PhysicalEngineVoice.InlineSix?620:voice==PhysicalEngineVoice.AirCooledFour?460:voice==PhysicalEngineVoice.InlineFour?520:760)/rate);
                dcStep=1-Math.Exp(-2*Math.PI*25/rate);intakeStep=1-Math.Exp(-2*Math.PI*(voice==PhysicalEngineVoice.InlineFour?900:1450)/rate);chestStep=1-Math.Exp(-2*Math.PI*210/rate);
            }
            load=Math.Max(0,Math.Min(1,load));int cylinders=(voice==PhysicalEngineVoice.InlineSix||voice==PhysicalEngineVoice.RacingV6)?6:voice==PhysicalEngineVoice.CrossPlaneV8?8:4;
            firing+=Math.Min(20000,rpm)*cylinders/(120d*rate);
            if(firing>=1){firing-=Math.Floor(firing);float colour=voice==PhysicalEngineVoice.BoxerFour?(firingIndex%4<2?1.15f:.85f):voice==PhysicalEngineVoice.AirCooledFour?(firingIndex%2==0?1.10f:.90f):1;if(voice==PhysicalEngineVoice.InlineFour)colour*=1+(float)(random/(double)uint.MaxValue*2-1)*(.012f+.022f*load);pressure+=(.5+.55*load)*colour;firingIndex++;FiringEvents++;}
            pressure*=decay;pipe+=(pressure-pipe)*pipeStep;dc+=(pipe-dc)*dcStep;
            crank+=rpm/(60d*rate);crank-=Math.Floor(crank);random^=random<<13;random^=random>>17;random^=random<<5;
            double noise=random/(double)uint.MaxValue*2-1;intake+=(noise-intake)*intakeStep;
            double fundamental=Math.Sin(crank*Math.PI*2),second=Math.Sin(crank*Math.PI*4);
            double body=(pipe-dc)*.95+fundamental*.055+second*.035;
            if(voice==PhysicalEngineVoice.InlineFour)
            {
                // A fuller low exhaust body and softer intake replace the thin
                // regular buzz. Combustion timing remains the actual four-cylinder RPM.
                double exhaust=pipe-dc;chest+=(exhaust-chest)*chestStep;
                body=exhaust*.74+chest*.52+fundamental*.032+second*.018;
                return (float)Math.Tanh(body+intake*(.018+.055*load));
            }
            if(voice==PhysicalEngineVoice.AirCooledFour)body+=Math.Sin(crank*Math.PI*10)*.025;
            return (float)Math.Tanh(body+intake*(.025+.10*load));
        }
    }
    public sealed class TyreGripNoiseSynth
    {
        double phase;float low,high,grain;
        public float Sample(float noise,float edge,float slide,float spin,float hz,int rate)
        {
            if(rate<8000)return 0;
            low+=(noise-low)*.13f;high+=(low-high)*.025f;grain+=(noise-grain)*.4f;
            phase+=Math.Max(300,Math.Min(3000,hz))/rate;phase-=Math.Floor(phase);
            float tone=(float)(Math.Sin(phase*Math.PI*2)*.38+Math.Sin(phase*Math.PI*4)*.12);
            float band=(low-high)*1.8f;
            return (band*.65f+tone*.35f)*edge+(band*.45f+tone*.55f)*slide+(grain*.7f+tone*.3f)*spin;
        }
    }
}
