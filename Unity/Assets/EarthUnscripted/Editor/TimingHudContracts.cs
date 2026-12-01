using System;using System.IO;using Newtonsoft.Json.Linq;using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class TimingHudContracts
 {
  static int checks;static void Need(bool yes,string why){checks++;if(!yes)throw new Exception(why);}
  static TrackTimingReference Reference(string driver,string context,TrackTimingLayout layout,double a,double b,double c)
  {var sub=new double[TrackTimingLayout.SubSectorCount];double old=0;for(int i=0;i<TrackTimingLayout.SubSectorCount;i++){double speed=layout.SubMain[i]==0?a/100:layout.SubMain[i]==1?b/100:c/100;sub[i]=(layout.SubEnds[i]-old)*speed;old=layout.SubEnds[i];}return new TrackTimingReference(driver,context,layout.Identity,a+b+c,new[]{a,b,c},sub);}
  static void Lap(TrackTimingRun run,double a,double b,double c,bool valid=true)
  {
   run.Start(0);for(int at=25;at<300;at+=25){double elapsed=at<=100?at*a/100:at<=200?a+(at-100)*b/100:a+b+(at-200)*c/100;run.Observe(at,elapsed,true);}run.Complete(a+b+c,valid);
  }
  public static void Run()
  {
   var layout=new TrackTimingLayout(300,"same-track",100,200,"fixture");for(int sector=0;sector<3;sector++){int count=0;foreach(int main in layout.SubMain)if(main==sector)count++;Need(count==6,"Exactly six splits per main sector required");}
   var book=new TrackTimingBook();book.ImportValidReference(Reference("Bert","dry",layout,20,20,20));var run=new TrackTimingRun(layout,book,"Bert","dry");Lap(run,18,18,18);Need(run.LastMainLeds[2]==TimingLed.SessionBest,"Fixture did not produce previous purple sector");run.Start(0);for(int i=0;i<3;i++)Need(run.DisplayMainLed(i)==TimingLed.Unavailable,"Old main-sector colour leaked into new lap");for(int i=0;i<TrackTimingLayout.SubSectorCount;i++)Need(run.DisplaySubLed(i)==TimingLed.Unavailable,"Old mini-sector colour leaked into new lap");run.Observe(50,8,true);run.Observe(100,16,true);Need(run.DisplayMainLed(0)==TimingLed.SessionBest,"Completed current sector has no new colour");Need(run.DisplayMainLed(1)==TimingLed.Unavailable&&run.DisplaySubLed(9)==TimingLed.Unavailable,"Future sector coloured by previous lap");run.Abort("fixture partial");Need(run.RecentLaps.Count==1,"Aborted partial was shown as complete lap");
   bool legacyShapeRejected=false;try{new TrackTimingReference("Bert","dry",layout.Identity,60,new[]{20d,20,20},new[]{6d,6,6,6,6,6,6,6,6,6});}catch(ArgumentException){legacyShapeRejected=true;}Need(legacyShapeRejected,"Ten-split reference admitted under eighteen-split identity");
   var otherBook=new TrackTimingBook();var actual=new TrackTimingRun(layout,otherBook,"Bert","dry");Lap(actual,18,22,20);Lap(actual,20,18,21);Need(actual.BestLap==59&&actual.TheoreticalBestLap==56,"Theoretical best is not three fastest main sectors");Lap(actual,1,1,1,false);Need(actual.TheoreticalBestLap==56&&actual.BestLap==59,"Invalid lap contaminated best sectors");Need(actual.RecentLaps[0].Seconds==3&&!actual.RecentLaps[0].Valid,"Invalid completed lap missing or not labelled invalid");Need(actual.IsFastestLap(actual.RecentLaps[1])&&!actual.IsFastestLap(actual.RecentLaps[0]),"Only valid fastest lap should be purple");Need(actual.RecentLaps[1].Seconds==59,"Newest completed lap not first");otherBook.ImportValidReference(Reference("Stig","dry",layout,1,1,1));Need(actual.TheoreticalBestLap==56,"Another driver contaminated personal theoretical");var wet=new TrackTimingRun(layout,otherBook,"Bert","wet");Need(wet.TheoreticalBestLap==0,"Weather/context contaminated theoretical best");
   for(int i=0;i<15;i++)Lap(actual,20+i,21,22);Need(actual.RecentLaps.Count==12&&actual.RecentLaps[0].Number==18&&actual.RecentLaps[11].Number==7,"History did not retain latest12 in descending order");for(int i=1;i<12;i++)Need(actual.RecentLaps[i-1].Number>actual.RecentLaps[i].Number,"Lap list order incorrect");actual.Start(0);Need(actual.RecentLaps.Count==12&&actual.TheoreticalBestLap==56,"New lap cleared history or theoretical record");
   File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-timing-hud-checks.json",new JObject{["passed"]=true,["checks"]=checks,["recentLapCapacity"]=12,["theoreticalFromValidPersonalMainSectors"]=true,["newLapClearsDisplayedSectorAndMiniSectorColours"]=true}.ToString());
  }
 }
}
