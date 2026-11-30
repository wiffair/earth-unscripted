using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted {
// Private QA trace analyst: observations and optional candidate hypotheses only.
// Never writes a vehicle command, grip estimate, pose or geometry.
public sealed class StigTraceBriefing {
 sealed class Row {public double Distance,Time,Speed,Throttle,Brake,Grip,Error;}
 sealed class Trace {
  public readonly List<Row> Rows=new List<Row>();public double Duration,Length;
  public Trace(string file,double duration,double length) {
   Duration=duration;Length=length;using(var reader=new StreamReader(file)) {
    var h=reader.ReadLine().Split(',');var map=new Dictionary<string,int>();for(int i=0;i<h.Length;i++)map[h[i]]=i;
    double previous=0,travel=0;bool first=true;
    while(!reader.EndOfStream) {var line=reader.ReadLine();if(string.IsNullOrWhiteSpace(line))continue;var a=line.Split(',');if(a.Length!=h.Length)throw new InvalidDataException("Incomplete trace row");
     double V(string k){double v=double.Parse(a[map[k]],CultureInfo.InvariantCulture);if(double.IsNaN(v)||double.IsInfinity(v))throw new InvalidDataException("Nonfinite trace");return v;}
     double source=V("source_station_metres");if(first){travel=source;first=false;}else {double delta=source-previous;if(delta<-length*.5)delta+=length;else if(delta>length*.5)delta-=length;if(delta<-.001)throw new InvalidDataException("Reverse trace not eligible for advice");travel+=delta;}previous=source;
     Rows.Add(new Row{Distance=travel,Time=V("lap_seconds"),Speed=V("speed_kph"),Throttle=V("throttle_percent"),Brake=V("brake_percent"),Grip=V("learned_grip"),Error=Math.Abs(V("line_error_metres"))});if(Rows.Count>400000)throw new InvalidDataException("Trace bound");
    }
   }if(Rows.Count<100)throw new InvalidDataException("Insufficient trace samples");
  }
  public double At(double d) {if(d<=0)return 0;if(d>=Length)return Duration;int lo=0,hi=Rows.Count-1;while(lo+1<hi){int m=(lo+hi)/2;if(Rows[m].Distance<d)lo=m;else hi=m;}var a=Rows[lo];var b=Rows[hi];if(d<a.Distance)return a.Time*d/Math.Max(.0001,a.Distance);return a.Time+(b.Time-a.Time)*Math.Max(0,Math.Min(1,(d-a.Distance)/Math.Max(.000001,b.Distance-a.Distance)));}
  public double Mean(double start,double end,Func<Row,double> field) {double sum=0;int count=0;foreach(var r in Rows)if(r.Distance>=start&&r.Distance<=end){sum+=field(r);count++;}return count>0?sum/count:0;}
 }
 readonly Trace reference;readonly string referenceSetup;readonly JObject referenceCondition;readonly double length;
 public StigTraceBriefing(string folder,double expectedLength) {
  var result=JObject.Parse(File.ReadAllText(Path.Combine(folder,"result.json")));var lap=((JArray)result["laps"]).OfType<JObject>().Single(x=>(string)x["phase"]=="stig_learning_11");if((bool?)lap["valid"]!=true)throw new InvalidDataException("Reference must remain a valid measured lap");
  var proof=JObject.Parse(File.ReadAllText(Path.Combine(folder,"planned-racing-line-stig_learning_11.json")));length=(double)proof["sourceCentreLineLengthMetres"];if(Math.Abs(length-expectedLength)>.01)throw new InvalidDataException("Reference route differs");length=expectedLength;referenceSetup=(string)proof["setupIdentity"];referenceCondition=(JObject)lap["endCondition"];
  reference=new Trace(Path.Combine(folder,"actual-racing-line-stig_learning_11.csv"),(double)lap["simulationLapSeconds"],length);
 }
 public JObject Initial(string folder,JObject currentProof,float actualGrip,string context) {
  var result=JObject.Parse(File.ReadAllText(Path.Combine(folder,"result.json")));var lap=((JArray)result["laps"]).OfType<JObject>().Single(x=>(string)x["phase"]=="stig_learning_12");
  var brief=Build(Path.Combine(folder,"actual-racing-line-stig_learning_12.csv"),currentProof,(double)lap["simulationLapSeconds"],(bool)lap["valid"],actualGrip,context,"retained lap12 versus best valid lap11");
  var measured=JObject.Parse(File.ReadAllText(Path.Combine(folder,"planned-racing-line-stig_learning_12.json")));
  foreach(var c in ((JArray)brief["candidates"]).OfType<JObject>()) {
   int id=(int)c["cornerId"];var old=((JArray)measured["corners"]).OfType<JObject>().Single(v=>(int)v["id"]==id)["parameters"];var now=((JArray)currentProof["corners"]).OfType<JObject>().Single(v=>(int)v["id"]==id)["parameters"];
   c["measuredParameters"]=old.DeepClone();c["loadedParameters"]=now.DeepClone();
   foreach(string k in new[]{"entryWidthFraction","apexProgress","insideWidthFraction","exitWidthFraction"})if((float)old[k]!=(float)now[k]) {c["action"]="observe";c["reason"]="Retained trace used different geometry from the loaded tested line; collect a comparable fresh lap before proposing another geometry change";break;}
  }
  return brief;
 }
 public JObject Build(string file,JObject proof,double seconds,bool valid,float actualGrip,string context,string source) {
  var current=new Trace(file,seconds,length);string setup=(string)proof["setupIdentity"];var candidates=new JArray();
  foreach(var c in ((JArray)proof["corners"]).OfType<JObject>()) {
   double a=(double)c["sourceStartMetres"],b=Math.Min(length,(double)c["sourceEndMetres"]);double cg=current.Mean(a,b,r=>r.Grip),rg=reference.Mean(a,b,r=>r.Grip);double loss=(current.At(b)-current.At(a))-(reference.At(b)-reference.At(a));
   bool exitWeave=a<465&&b>400||a<985&&b>945||a<1360&&b>1305;
   bool comparable=valid&&setup==referenceSetup&&context=="paved/dry"&&Math.Abs(actualGrip-(double)referenceCondition["grip"])<.01;
   bool gripConfounded=Math.Abs(cg-rg)>Math.Max(.01,rg*.1);
   string action=!comparable||(!exitWeave&&gripConfounded)||loss<.03&&!exitWeave?"observe":"considerGeometry";
   candidates.Add(new JObject{["cornerId"]=c["id"].DeepClone(),["sourceStartMetres"]=a,["sourceEndMetres"]=b,["lossSeconds"]=loss,["currentSeconds"]=current.At(b)-current.At(a),["referenceSeconds"]=reference.At(b)-reference.At(a),["referenceEstimatedGrip"]=rg,["currentEstimatedGrip"]=cg,["referenceSetupIdentity"]=referenceSetup,["currentSetupIdentity"]=setup,["context"]=context,["actualGrip"]=actualGrip,["action"]=action,["suggestedExperiment"]=exitWeave?"smaller_exit_offset":"consider_entry_tracking",["hypothesis"]=exitWeave?"exit_weave":"local_time_loss",["gripConfounded"]=gripConfounded,["currentMeanLineErrorMetres"]=current.Mean(a,b,r=>r.Error),["currentMeanThrottlePercent"]=current.Mean(a,b,r=>r.Throttle),["referenceMeanThrottlePercent"]=reference.Mean(a,b,r=>r.Throttle),["reason"]=!comparable?"Conditions or validity differ: observation only":exitWeave?"Prior physical traces show steering follows an exit-line S; optionally investigate a smaller exit offset, never force a line":gripConfounded?"Lower estimated grip confounds time difference; observe acceleration response, do not assume higher friction":"Measured local time difference; driver may choose, defer or reject a bounded experiment"});
  }
  var ordered=new JArray(candidates.OfType<JObject>().OrderByDescending(c=>(string)c["action"]=="considerGeometry").ThenByDescending(c=>(double)c["lossSeconds"]));
  return new JObject{["schemaVersion"]=1,["advisoryOnly"]=true,["source"]=source,["referenceLap"]=11,["currentLapValid"]=valid,["context"]=context,["referenceSetupIdentity"]=referenceSetup,["currentSetupIdentity"]=setup,["lapDeltaSeconds"]=seconds-reference.Duration,["candidates"]=ordered,["observations"]=new JArray("Prior620m/1015m braking pulses correlate with planned/source curvature spikes; do not ignore a legitimate bend or raise grip from this briefing.","Prior exit steering reversals follow planned-line S shapes with little rear slip; distinguish line choice/tracking from traction.","Estimated grip differences are observations, not measured road-friction changes. Every suggestion may be declined.")};
 }
}}
