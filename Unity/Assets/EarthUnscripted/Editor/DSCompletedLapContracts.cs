// PREPARED ONLY. Do not compile/run until coordinator authorizes after owner manual play.
// Intended console/pure checks against the NEW actual runtime assembly, not old C9.
using System;
using EarthUnscripted;
using EarthUnscripted.Core;
public static class DSCompletedLapContracts {
 static int checks;
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
 static CircuitSession.PlayerLapCompletion Receipt(bool valid,bool incident,float[] splits,OwnedCar owned)=>new CircuitSession.PlayerLapCompletion("native-session",0,2,3,179.68539f,33,valid,incident,splits,owned,owned.id,"fixture-circuit","fixture-layout","fixture-rules","dry-day","dry-day","setup0","setup0",true);
 public static int Run(){
  checks=0;
  var owned=GarageRules.CreateDefault().Active;var splits=new[]{50f,60f,69.68539f};var valid=Receipt(true,false,splits,owned);
  Check(valid.Clean&&valid.TrackerValid&&!valid.HadIncident,"Clean is actual tracker validity AND no incident");
  Check(!Receipt(false,false,splits,owned).Clean,"Native invalid finished lap remains invalid");
  Check(!Receipt(true,true,splits,owned).Clean,"Incident lap is not silently cleaned even if tracker valid");
  Check(!Receipt(false,true,splits,owned).Clean,"Both reasons retained");
  var unknown=new CircuitSession.PlayerLapCompletion("native-session",1,2,3,179.68539f,33,true,false,splits,owned,owned.id,"fixture-circuit","fixture-layout","fixture-rules","dry-day","dry-day","setup0","setup0",false);
  Check(unknown.TrackerValid&&!unknown.TrackLimitsVerified&&!unknown.Clean,"Unknown boundary does not invent four-out, but cannot claim a clean verified completion");
  for(int bits=0;bits<8;bits++)
  {bool trackerValid=(bits&1)!=0,incident=(bits&2)!=0,verified=(bits&4)!=0;Check(CircuitSession.CompletedLapIsClean(trackerValid,incident,verified)==(trackerValid&&!incident&&verified),"Completed qualification matrix "+bits);}
  bool completedWasVerified=false;bool nextLapIsVerified=true;
  Check(!CircuitSession.CompletedLapIsClean(true,false,completedWasVerified)&&CircuitSession.CompletedLapIsClean(true,false,nextLapIsVerified),"Completed unknown flag must not be replaced by next-lap verified flag");
  splits[0]=999;Check(valid.Sectors[0]==50,"Native sectors defensively captured");var exposed=valid.Sectors;exposed[1]=999;Check(valid.Sectors[1]==60,"Subscriber cannot mutate captured sectors");
  owned.engine=3;Check(valid.Car.engine==0,"Native starting car snapshot defensively captured");var car=valid.Car;car.engine=2;Check(valid.Car.engine==0,"Subscriber cannot mutate captured car");
  Check(valid.SessionId=="native-session"&&valid.Mode==0&&valid.CompletedLaps==2&&valid.TrackerSerialAfterCrossing==3,"Native session/mode/count identity retained");
  Check(valid.CarId==owned.id&&valid.CurrentCarId==owned.id&&valid.StartPhysicalSetup=="setup0"&&valid.FinishPhysicalSetup=="setup0","Car/setup provenance retained");
  var aborted=new CircuitSession.PlayerLapAbortion("native-session",0,4,12.25f,.01f,180,true,"Missed checkpoint · restart at the line","fixture-circuit","fixture-rules",owned);
  Check(aborted.ArmedBeforeAbort&&aborted.TrackerSerial==4&&aborted.ElapsedBeforeAbortTickSeconds==12.25f&&aborted.AbortTickSeconds==.01f,"Abort keeps pre-tick state rather than inventing completed time");
  Check(aborted.Reason=="Missed checkpoint · restart at the line","Native abort reason retained synchronously");
  var tracker=new LapTracker(600,6);tracker.Reset(599);Check(tracker.Tick(.1f,1,true,20,true)==LapEvent.Started,"Production tracker fixture crosses start");tracker.Invalidate("Fixture track-limit violation");LapEvent outcome=LapEvent.None;
  for(int p=2;p<=600;p++)outcome=tracker.Tick(.1f,p==600?0:p,true,10,true);
  Check(outcome==LapEvent.Finished&&!tracker.LastValid&&tracker.LastTime>50,"Actual production tracker completes an invalid lap without discarding its time");
  var invalid=Receipt(tracker.LastValid,false,tracker.LastSectors,owned);Check(!invalid.Clean,"Diagnostic validity follows actual invalid production tracker");
  Check(PrivateManualCarComparison.StoppedSwitchAllowed(0,0,0,true,true,true,true),"Stopped human scope admitted");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(.08,0,0,true,true,true,true),"Moving boundary refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(0,.08,0,true,true,true,true),"Rotating boundary refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(0,0,.051,true,true,true,true),"Throttle not released refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(0,0,0,false,true,true,true),"Unsupported car refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(0,0,0,true,false,true,true),"Live-driving switch refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(0,0,0,true,true,false,true),"Nonhuman input refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(0,0,0,true,true,true,false),"Active incompatible activity refused");
  Check(!PrivateManualCarComparison.StoppedSwitchAllowed(double.NaN,0,0,true,true,true,true),"Unknown speed refused");
  Console.WriteLine("DS completion DTO/production tracker/stopped contracts PASS "+checks);return checks;
 }
}
