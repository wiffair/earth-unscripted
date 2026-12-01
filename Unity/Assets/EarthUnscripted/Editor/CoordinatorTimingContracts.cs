using System;
using EarthUnscripted.Core;
static class TimingContracts
{
    static int count;
    static void Need(bool value,string label){count++;if(!value)throw new Exception(label);}
    static TrackTimingRun Lap(TrackTimingBook book,string driver,string context,double seconds,bool valid=true)
    {
        var run=new TrackTimingRun(TrackTimingLayout.EqualThirds(3000,"TEST"),book,driver,context);run.Start(0);
        for(int p=25;p<3000;p+=25)run.Observe(p,seconds*p/3000d,true);
        run.Complete(seconds,valid);return run;
    }
    public static int Main()
    {
        var book=new TrackTimingBook();var a=Lap(book,"INSTRUCTOR","SETUP-A",30);
        Need(a.LastValid,"native valid lap with complete coverage");Need(Math.Abs(a.BestLap-30)<1e-8,"best native lap");
        Need(Math.Abs(a.MainSeconds[0]-10)<1e-8&&Math.Abs(a.MainSeconds[1]-10)<1e-8,"interpolated main sectors");
        Need(a.CompletedSub==18&&a.CompletedMain==3,"exactly three mains and eighteen minis");
        Need(a.MainLeds[0]==TimingLed.Pending,"first reference must not invent measured improvement");
        var faster=Lap(book,"INSTRUCTOR","SETUP-A",27);
        Need(faster.MainLeds[0]==TimingLed.SessionBest,"purple session record");
        var b=Lap(book,"STIG","SETUP-A",33);var own=Lap(book,"STIG","SETUP-A",30);
        Need(own.MainLeds[0]==TimingLed.PersonalBest,"green own improvement slower than overall");
        var slow=Lap(book,"STIG","SETUP-A",36);Need(slow.MainLeds[0]==TimingLed.Slower,"yellow slower own sector");
        var invalid=Lap(book,"STIG","SETUP-A",24,false);Need(!invalid.LastValid&&invalid.MainLeds[0]==TimingLed.Invalid,"invalid times never coloured records");
        Need(Math.Abs(invalid.BestLap-30)<1e-8,"invalid does not replace personal best");Need(Math.Abs(invalid.SessionBestLap-27)<1e-8,"invalid does not replace overall best");
        var other=Lap(book,"STIG","SETUP-B",50);Need(Math.Abs(other.BestLap-50)<1e-8&&Math.Abs(other.SessionBestLap-50)<1e-8,"setup isolation");
        var tie=Lap(book,"INSTRUCTOR","SETUP-A",27);Need(tie.MainLeds[0]==TimingLed.Pending,"tie not claimed new record");
        var jump=new TrackTimingRun(a.Layout,book,"HUMAN","SETUP-A");jump.Start(0);jump.Observe(500,5,true);jump.Complete(20,true);
        Need(!jump.LastValid&&!jump.CompleteCoverage,"display missing coverage never invents sector records");
        var reverse=new TrackTimingRun(a.Layout,book,"HUMAN","SETUP-A");reverse.Start(0);reverse.Observe(25,1,true);reverse.Observe(10,2,true);Need(!reverse.CompleteCoverage,"reverse observation loses display coverage");
        var partial=new TrackTimingRun(a.Layout,book,"HUMAN","SETUP-A");partial.Start(3,.03);partial.Observe(53,.53,true);Need(Math.Abs(partial.Elapsed-.53)<1e-8,"post-crossing fractional remainder preserved");partial.Abort("native checkpoint abort");Need(!partial.LastValid&&!partial.Running,"native abort preserved");
        var invalidLive=new TrackTimingRun(a.Layout,book,"HUMAN","SETUP-A");invalidLive.Start(0);for(int p=25;p<=1100;p+=25)invalidLive.Observe(p,p/100d,true);invalidLive.Observe(1125,11.25,false);Need(invalidLive.MainLeds[0]==TimingLed.Invalid,"late invalidation clears provisional sector colour");
        var asym=new TrackTimingLayout(3000,"UNEQUAL",500,2300,"Verified fixture test");Need(asym.SubEnds.Length==18&&asym.SubEnds[17]==3000,"unequal mains six splits per main");
        for(int i=1;i<18;i++)Need(asym.SubEnds[i]>asym.SubEnds[i-1],"ordered mini boundary "+i);
        var refBook=new TrackTimingBook();refBook.ImportValidReference(new TrackTimingReference("INSTRUCTOR","X",a.Layout.Identity,30,a.MainSeconds,a.SubSeconds));Need(refBook.OverallLap("X",a.Layout.Identity)==30,"explicit valid import");
        bool rejected=false;try{new TrackTimingReference("INSTRUCTOR","X",a.Layout.Identity,20,a.MainSeconds,a.SubSeconds);}catch(ArgumentException){rejected=true;}Need(rejected,"inconsistent external split totals rejected");
        Console.WriteLine("PASS "+count+" display timing contracts");return 0;
    }
}
