using System;
using System.Collections.Generic;

namespace EarthUnscripted.Core
{
    // Additive display timing only. Production LapTracker remains the sole native
    // lap/checkpoint/record authority and its historical equal-third sectors stay intact.
    public enum TimingLed { Unavailable, Pending, Slower, PersonalBest, SessionBest, Invalid }

    public sealed class TrackTimingLayout
    {
        public const int SubSectorsPerMain=6, SubSectorCount=18;
        public readonly double Length;
        public readonly string Identity, MainProvenance, SubProvenance,Evidence;
        public readonly double[] MainEnds, SubEnds;
        public readonly int[] SubMain;
        public TrackTimingLayout(double length,string identity,double first,double second,string provenance,string evidence=null)
        {
            if(!Finite(length)||length<100||!Finite(first)||!Finite(second)||first<=0||second<=first||second>=length)throw new ArgumentException("Ordered timing boundaries required");
            Length=length;MainEnds=new[]{first,second,length};MainProvenance=provenance??"Unspecified boundary source";Evidence=evidence??MainProvenance;
            SubProvenance="18 synthetic subdivisions: six evenly spaced within each main sector";
            SubEnds=new double[SubSectorCount];SubMain=new int[SubSectorCount];
            double start=0;
            for(int sector=0;sector<3;sector++)
            {
                double span=MainEnds[sector]-start;
                for(int split=1;split<=SubSectorsPerMain;split++)
                {
                    int index=sector*SubSectorsPerMain+split-1;
                    SubEnds[index]=start+span*split/SubSectorsPerMain;SubMain[index]=sector;
                }
                start=MainEnds[sector];
            }
            Identity=(identity??"")+"|display-sectors-v2-six-per-main|"+MainProvenance+"|"+first.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+second.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+length.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        }
        public static TrackTimingLayout EqualThirds(double length,string identity)=>new TrackTimingLayout(length,identity,length/3,length*2/3,"Approximate equal-distance main sectors; official timing lines unavailable");
        internal static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
    }

    public sealed class TrackTimingReference
    {
        public readonly string Driver,Context,Layout;
        public readonly double Lap;
        public readonly double[] Main,Sub;
        public TrackTimingReference(string driver,string context,string layout,double lap,double[] main,double[] sub)
        {
            if(string.IsNullOrEmpty(driver)||string.IsNullOrEmpty(context)||string.IsNullOrEmpty(layout)||!TrackTimingLayout.Finite(lap)||lap<=0||main==null||main.Length!=3||sub==null||(sub.Length!=10&&sub.Length!=TrackTimingLayout.SubSectorCount))throw new ArgumentException("Complete valid timing reference required");
            if(layout.Contains("|display-sectors-v2-six-per-main|")&&sub.Length!=TrackTimingLayout.SubSectorCount)throw new ArgumentException("Eighteen split values required by this layout identity");
            double a=0,b=0;foreach(double x in main){if(!TrackTimingLayout.Finite(x)||x<=0)throw new ArgumentException("Invalid main split");a+=x;}
            foreach(double x in sub){if(!TrackTimingLayout.Finite(x)||x<=0)throw new ArgumentException("Invalid mini split");b+=x;}
            if(Math.Abs(a-lap)>.02||Math.Abs(b-lap)>.02)throw new ArgumentException("Split totals do not match native lap time");
            Driver=driver;Context=context;Layout=layout;Lap=lap;Main=(double[])main.Clone();Sub=(double[])sub.Clone();
        }
    }

    public sealed class TrackTimingBook
    {
        sealed class Best
        {
            public double Lap;public readonly double[] Main=new double[3],Sub;
            public Best(int subCount){Sub=new double[subCount];}
            public void Add(TrackTimingReference record){if(Lap==0||record.Lap<Lap)Lap=record.Lap;for(int i=0;i<3;i++)if(Main[i]==0||record.Main[i]<Main[i])Main[i]=record.Main[i];for(int i=0;i<Sub.Length;i++)if(Sub[i]==0||record.Sub[i]<Sub[i])Sub[i]=record.Sub[i];}
        }
        readonly Dictionary<string,Best> overall=new Dictionary<string,Best>(),personal=new Dictionary<string,Best>();
        static string Key(string context,string layout)=>context.Length+":"+context+layout;
        static string Person(string driver,string context,string layout)=>driver.Length+":"+driver+Key(context,layout);
        Best Get(Dictionary<string,Best> rows,string key){return rows.TryGetValue(key,out var best)?best:null;}
        public void ImportValidReference(TrackTimingReference record)
        {
            if(record==null)throw new ArgumentNullException(nameof(record));string k=Key(record.Context,record.Layout),p=Person(record.Driver,record.Context,record.Layout);
            if(!overall.TryGetValue(k,out var global))overall[k]=global=new Best(record.Sub.Length);if(!personal.TryGetValue(p,out var own))personal[p]=own=new Best(record.Sub.Length);global.Add(record);own.Add(record);
        }
        public double PersonalLap(string driver,string context,string layout)=>Get(personal,Person(driver,context,layout))?.Lap??0;
        public double PersonalTheoreticalLap(string driver,string context,string layout)
        {var best=Get(personal,Person(driver,context,layout));if(best==null)return 0;double total=0;foreach(double seconds in best.Main){if(seconds<=0)return 0;total+=seconds;}return total;}
        public double OverallLap(string context,string layout)=>Get(overall,Key(context,layout))?.Lap??0;
        public TimingLed Compare(string driver,string context,string layout,int index,bool main,double seconds,double resolution)
        {
            var global=Get(overall,Key(context,layout));var own=Get(personal,Person(driver,context,layout));
            double g=global==null?0:main?global.Main[index]:global.Sub[index];double p=own==null?0:main?own.Main[index]:own.Sub[index];
            if(g<=0&&p<=0)return TimingLed.Pending;
            // Ties within display resolution are neutral; they are not new records.
            if(g>0&&seconds<g-resolution)return TimingLed.SessionBest;
            if(p>0&&seconds<p-resolution)return TimingLed.PersonalBest;
            if(p>0&&seconds>p+resolution)return TimingLed.Slower;
            return TimingLed.Pending;
        }
    }

    public sealed class TrackTimingLap
    {
        public readonly int Number;public readonly double Seconds;public readonly bool Valid;
        public TrackTimingLap(int number,double seconds,bool valid){Number=number;Seconds=seconds;Valid=valid;}
    }
    public sealed class TrackTimingRun
    {
        public readonly TrackTimingLayout Layout;public readonly string Driver,Context;
        readonly TrackTimingBook book;readonly List<TrackTimingLap> recent=new List<TrackTimingLap>(12);int completedLaps;
        public IReadOnlyList<TrackTimingLap> RecentLaps=>recent;
        public double TheoreticalBestLap=>book.PersonalTheoreticalLap(Driver,Context,Layout.Identity);
        public TimingLed DisplayMainLed(int index)=>index<CompletedMain?MainLeds[index]:Running?TimingLed.Unavailable:LastMainLeds[index];
        public TimingLed DisplaySubLed(int index)=>index<CompletedSub?SubLeds[index]:Running?TimingLed.Unavailable:LastSubLeds[index];
        public bool IsFastestLap(TrackTimingLap lap)=>lap!=null&&lap.Valid&&BestLap>0&&Math.Abs(lap.Seconds-BestLap)<.000001;
        void RememberLap(double seconds,bool valid)
        {if(!TrackTimingLayout.Finite(seconds)||seconds<=0)return;recent.Insert(0,new TrackTimingLap(++completedLaps,seconds,valid));if(recent.Count>12)recent.RemoveAt(recent.Count-1);}
        public readonly double[] MainSeconds=new double[3],SubSeconds=new double[TrackTimingLayout.SubSectorCount];
        public readonly TimingLed[] MainLeds=new TimingLed[3],SubLeds=new TimingLed[TrackTimingLayout.SubSectorCount];
        public readonly double[] LastMainSeconds=new double[3],LastSubSeconds=new double[TrackTimingLayout.SubSectorCount];
        public readonly TimingLed[] LastMainLeds=new TimingLed[3],LastSubLeds=new TimingLed[TrackTimingLayout.SubSectorCount];
        public bool Running{get;private set;}public bool Valid{get;private set;}public bool CompleteCoverage{get;private set;}
        public double Elapsed{get;private set;}public double LastLap{get;private set;}public bool LastValid{get;private set;}
        public string Status{get;private set;}="Cross the start line";
        public double BestLap=>book.PersonalLap(Driver,Context,Layout.Identity);
        public double SessionBestLap=>book.OverallLap(Context,Layout.Identity);
        public int CompletedMain{get;private set;}public int CompletedSub{get;private set;}
        double previousProgress,previousElapsed,mainCumulative,subCumulative;
        const double Resolution=.001;
        public TrackTimingRun(TrackTimingLayout layout,TrackTimingBook references,string driver,string context)
        {Layout=layout??throw new ArgumentNullException(nameof(layout));book=references??throw new ArgumentNullException(nameof(references));Driver=driver??throw new ArgumentNullException(nameof(driver));Context=context??throw new ArgumentNullException(nameof(context));}
        public void Start(double progress,double elapsed=0)
        {
            Array.Clear(MainSeconds,0,3);Array.Clear(SubSeconds,0,SubSeconds.Length);Array.Clear(MainLeds,0,3);Array.Clear(SubLeds,0,SubLeds.Length);
            CompletedMain=CompletedSub=0;previousProgress=previousElapsed=mainCumulative=subCumulative=Elapsed=0;Running=Valid=CompleteCoverage=true;Status="Valid lap";
            Observe(progress,elapsed,true);
        }
        public void Observe(double progress,double elapsed,bool validSoFar)
        {
            if(!Running)return;
            if(!TrackTimingLayout.Finite(progress)||!TrackTimingLayout.Finite(elapsed)||progress<-.001||progress>Layout.Length+.001||elapsed<previousElapsed-.0001){CompleteCoverage=false;Valid=false;Status="Timing observation unavailable";return;}
            Elapsed=elapsed;
            if(!validSoFar){Valid=false;Status="Invalid / unverified lap";}
            double delta=progress-previousProgress;
            // Display coverage is conservative. This never changes native validity,
            // forces, course progress, checkpoint acceptance or the real lap timer.
            if(delta<-.1||delta>100){CompleteCoverage=false;Status="Split coverage unavailable";}
            if(delta>0&&CompleteCoverage)
            {
                while(CompletedMain<3&&Layout.MainEnds[CompletedMain]<=progress+.000001)
                {
                    double at=previousElapsed+(elapsed-previousElapsed)*(Layout.MainEnds[CompletedMain]-previousProgress)/delta;
                    MainSeconds[CompletedMain]=Math.Max(0,at-mainCumulative);mainCumulative=at;
                    MainLeds[CompletedMain]=Valid?book.Compare(Driver,Context,Layout.Identity,CompletedMain,true,MainSeconds[CompletedMain],Resolution):TimingLed.Invalid;CompletedMain++;
                }
                while(CompletedSub<SubSeconds.Length&&Layout.SubEnds[CompletedSub]<=progress+.000001)
                {
                    double at=previousElapsed+(elapsed-previousElapsed)*(Layout.SubEnds[CompletedSub]-previousProgress)/delta;
                    SubSeconds[CompletedSub]=Math.Max(0,at-subCumulative);subCumulative=at;
                    SubLeds[CompletedSub]=Valid?book.Compare(Driver,Context,Layout.Identity,CompletedSub,false,SubSeconds[CompletedSub],Resolution):TimingLed.Invalid;CompletedSub++;
                }
            }
            previousProgress=progress;previousElapsed=elapsed;
            if(!Valid)MarkInvalid();
        }
        public TrackTimingReference Complete(double nativeSeconds,bool nativeValid)
        {
            if(!Running)return null;
            Observe(Layout.Length,nativeSeconds,nativeValid);Running=false;LastLap=nativeSeconds;
            LastValid=Valid&&nativeValid&&CompleteCoverage&&CompletedMain==3&&CompletedSub==SubSeconds.Length&&nativeSeconds>0;
            RememberLap(nativeSeconds,LastValid);
            if(!LastValid){Valid=false;MarkInvalid();RememberLast();Status="Invalid / incomplete lap retained";return null;}
            RememberLast();
            var record=new TrackTimingReference(Driver,Context,Layout.Identity,nativeSeconds,MainSeconds,SubSeconds);book.ImportValidReference(record);Status="Valid lap completed";return record;
        }
        public void Abort(string reason){Running=false;Valid=LastValid=false;Status=reason??"Lap aborted";MarkInvalid();}
        void RememberLast(){Array.Copy(MainSeconds,LastMainSeconds,3);Array.Copy(SubSeconds,LastSubSeconds,SubSeconds.Length);Array.Copy(MainLeds,LastMainLeds,3);Array.Copy(SubLeds,LastSubLeds,SubLeds.Length);}
        void MarkInvalid(){for(int i=0;i<CompletedMain;i++)MainLeds[i]=TimingLed.Invalid;for(int i=0;i<CompletedSub;i++)SubLeds[i]=TimingLed.Invalid;}
    }
}
