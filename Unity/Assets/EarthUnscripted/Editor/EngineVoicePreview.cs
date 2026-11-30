using System;using System.IO;using Newtonsoft.Json.Linq;using EarthUnscripted.Core;
namespace EarthUnscripted.Editor {
    public sealed class BaselineEngineVoiceSynth
    {
        public long FiringEvents {get;private set;}
        double firing,crank,pressure,pipe,dc,intake;int firingIndex,rate;PhysicalEngineVoice previous;
        double decay,pipeStep,dcStep,intakeStep;uint random=947651;
        public float Sample(float rpm,float load,PhysicalEngineVoice voice,int sampleRate)
        {
            if(sampleRate<8000||rpm<=0||float.IsNaN(rpm)||float.IsInfinity(rpm))return 0;
            if(rate!=sampleRate||previous!=voice)
            {
                rate=sampleRate;previous=voice;decay=Math.Exp(-(voice==PhysicalEngineVoice.HighRevFour?150:voice==PhysicalEngineVoice.AirCooledFour?85:110)/(double)rate);
                pipeStep=1-Math.Exp(-2*Math.PI*(voice==PhysicalEngineVoice.HighRevFour?1100:voice==PhysicalEngineVoice.InlineSix?620:voice==PhysicalEngineVoice.AirCooledFour?460:760)/rate);
                dcStep=1-Math.Exp(-2*Math.PI*25/rate);intakeStep=1-Math.Exp(-2*Math.PI*1450/rate);
            }
            load=Math.Max(0,Math.Min(1,load));int cylinders=voice==PhysicalEngineVoice.InlineSix?6:voice==PhysicalEngineVoice.CrossPlaneV8?8:4;
            firing+=Math.Min(20000,rpm)*cylinders/(120d*rate);
            if(firing>=1){firing-=Math.Floor(firing);float colour=voice==PhysicalEngineVoice.BoxerFour?(firingIndex%4<2?1.15f:.85f):voice==PhysicalEngineVoice.AirCooledFour?(firingIndex%2==0?1.10f:.90f):1;pressure+=(.5+.55*load)*colour;firingIndex++;FiringEvents++;}
            pressure*=decay;pipe+=(pressure-pipe)*pipeStep;dc+=(pipe-dc)*dcStep;
            crank+=rpm/(60d*rate);crank-=Math.Floor(crank);random^=random<<13;random^=random>>17;random^=random<<5;
            double noise=random/(double)uint.MaxValue*2-1;intake+=(noise-intake)*intakeStep;
            double body=(pipe-dc)*.95+Math.Sin(crank*Math.PI*2)*.055+Math.Sin(crank*Math.PI*4)*.035;
            if(voice==PhysicalEngineVoice.AirCooledFour)body+=Math.Sin(crank*Math.PI*10)*.025;
            return (float)Math.Tanh(body+intake*(.025+.10*load));
        }
    }

    public static class EngineVoicePreview
    {
        static void Need(bool v,string why){if(!v)throw new Exception(why);}
        public static void Run()
        {
            string root=Path.GetDirectoryName(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT"));
            var before=new BaselineEngineVoiceSynth();var after=new PhysicalEngineVoiceSynth();const int rate=48000,seconds=14;
            using(var a=new BinaryWriter(File.Create(Path.Combine(root,"engine-before.wav"))))
            using(var b=new BinaryWriter(File.Create(Path.Combine(root,"engine-throatier.wav"))))
            {
                foreach(var writer in new[]{a,b}){writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+rate*seconds*2);writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);writer.Write((short)2);writer.Write((short)16);writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(rate*seconds*2);}
                double energyA=0,energyB=0,lowA=0,lowB=0,lowEnergyA=0,lowEnergyB=0;float peakA=0,peakB=0;
                for(int i=0;i<rate*seconds;i++)
                {
                    double t=i/(double)rate;float rpm=t<2?850:t<6?(float)(850+(t-2)/4*3650):t<6.3?(float)(4500-(t-6)/.3*1600):t<10?(float)(2900+(t-6.3)/3.7*2900):(float)(5800-(t-10)/4*4200);float load=t<2?.12f:t<6?.9f:t<6.3?.08f:t<10?.8f:.08f;
                    float x=before.Sample(rpm,load,PhysicalEngineVoice.InlineFour,rate),y=after.Sample(rpm,load,PhysicalEngineVoice.InlineFour,rate);
                    Need(!float.IsNaN(y)&&!float.IsInfinity(y)&&Math.Abs(y)<=1,"Engine sound is nonfinite or unbounded");
                    energyA+=x*x;energyB+=y*y;peakA=Math.Max(peakA,Math.Abs(x));peakB=Math.Max(peakB,Math.Abs(y));lowA+=(x-lowA)*.02;lowB+=(y-lowB)*.02;lowEnergyA+=lowA*lowA;lowEnergyB+=lowB*lowB;
                    float gain=(.12f+load*.17f)*.49f*1.8f;a.Write((short)(Math.Tanh(x*gain)*32760));b.Write((short)(Math.Tanh(y*gain)*32760));
                }
                Need(after.FiringEvents==before.FiringEvents,"Throat colour changed actual engine firing/RPM timing");Need(energyB>0&&peakB<=1,"Throatier engine is silent or clips");Need(lowEnergyB/energyB>lowEnergyA/energyA,"Throat colour did not increase low-frequency body");
                File.WriteAllText(Path.Combine(root,"engine-audio-verification.json"),new JObject{["passed"]=true,["voice"]="Brook inline-four; synthesized sound-design revision",["sameRpmLoadTrace"]=true,["actualFiringEventsUnchanged"]=true,["beforeRms"]=Math.Sqrt(energyA/(rate*seconds)),["afterRms"]=Math.Sqrt(energyB/(rate*seconds)),["beforePeak"]=peakA,["afterPeak"]=peakB,["beforeLowBandFraction"]=lowEnergyA/energyA,["afterLowBandFraction"]=lowEnergyB/energyB,["sampleRate"]=rate,["seconds"]=seconds}.ToString());
            }
        }
    }
}
