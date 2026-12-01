using System;using System.Collections.Generic;using System.IO;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted
{
 // Driver understanding only: never changes tyres, forces, skill or live safety.
 public sealed class StigTurnKnowledge
 {
  public sealed class Arm {public int Attempts,Clean,Failures;public float SpeedScale=1,TimeRatio=1,Risk;}
  public sealed class Turn {public readonly Arm[] Arms={new Arm(),new Arm(),new Arm(),new Arm(),new Arm()};public int Attempts;public JObject LastPrediction,LastOutcome;}
  readonly Dictionary<int,Turn> turns=new Dictionary<int,Turn>();
  public static int Key(float apex)=>Mathf.RoundToInt(apex/25);
  public Turn At(float apex){int k=Key(apex);if(!turns.TryGetValue(k,out var t))turns.Add(k,t=new Turn());return t;}
  public int Count=>turns.Count;
  static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
  public int Choose(float apex,float[] predicted)
  {
   if(predicted==null||predicted.Length!=5)throw new ArgumentException("Five bounded line predictions required");var t=At(apex);int best=-1;float score=float.PositiveInfinity,min=float.PositiveInfinity;foreach(float p in predicted)if(Finite(p)&&p>0)min=Mathf.Min(min,p);
   // Alternate useful untried lines with the best experienced/modelled line.
   bool explore=t.Attempts%2==1;bool hasUntried=false;for(int i=0;i<5;i++)if(t.Arms[i].Attempts==0&&predicted[i]<=min*1.25f)hasUntried=true;
   for(int i=0;i<5;i++)
   {if(!Finite(predicted[i])||predicted[i]<=0||explore&&hasUntried&&t.Arms[i].Attempts>0)continue;var a=t.Arms[i];float s=predicted[i]*(a.Attempts==0?1:a.TimeRatio)*(1+Mathf.Min(3,a.Risk));if(s<score){score=s;best=i;}}
   return best;
  }
  public void Learn(float apex,int line,float predictedSeconds,float actualSeconds,bool clean,bool confounded,bool speedFailure,float risk,JObject prediction,JObject outcome)
  {
   if(line<0||line>=5||!Finite(predictedSeconds)||predictedSeconds<=0||!Finite(actualSeconds)||actualSeconds<=0||!Finite(risk)||risk<0)throw new ArgumentException("Invalid turn observation");
   var t=At(apex);t.LastPrediction=(JObject)prediction.DeepClone();t.LastOutcome=(JObject)outcome.DeepClone();if(confounded)return;
   var a=t.Arms[line];a.Attempts++;t.Attempts++;a.TimeRatio=Mathf.Lerp(a.TimeRatio,Mathf.Clamp(actualSeconds/predictedSeconds,.5f,3),.25f);a.Risk=Mathf.Lerp(a.Risk,Mathf.Clamp(risk,0,4),.5f);
   if(clean){a.Clean++;a.SpeedScale=Mathf.Min(1,a.SpeedScale+.05f);}else{a.Failures++;if(speedFailure)a.SpeedScale=Mathf.Max(.5f,a.SpeedScale*.9f);}
  }
  public JObject Export()
  {
   var records=new JObject();foreach(var p in turns){var arms=new JArray();foreach(var a in p.Value.Arms)arms.Add(new JObject{["attempts"]=a.Attempts,["clean"]=a.Clean,["failures"]=a.Failures,["speedScale"]=a.SpeedScale,["timeRatio"]=a.TimeRatio,["risk"]=a.Risk});records[p.Key.ToString()]=new JObject{["attempts"]=p.Value.Attempts,["lines"]=arms,["lastPrediction"]=p.Value.LastPrediction,["lastOutcome"]=p.Value.LastOutcome};}return new JObject{["schema"]=1,["recipe"]="predict-drive-compare-lines-speed-v1",["turns"]=records};
  }
  public void Import(JObject data)
  {
   if(data==null||(int?)data["schema"]!=1||(string)data["recipe"]!="predict-drive-compare-lines-speed-v1"||!(data["turns"] is JObject records)||records.Count>10000)throw new InvalidDataException("Invalid turn knowledge");var next=new Dictionary<int,Turn>();
   foreach(var p in records.Properties())
   {
    if(!int.TryParse(p.Name,out int key)||key<0||key>8000||!(p.Value is JObject r)||!(r["lines"] is JArray arms)||arms.Count!=5||(int?)r["attempts"]==null||(int)r["attempts"]<0)throw new InvalidDataException("Invalid turn record");var t=new Turn{Attempts=(int)r["attempts"]};int total=0;
    for(int i=0;i<5;i++){var a=arms[i];int n=(int?)a["attempts"]??-1,c=(int?)a["clean"]??-1,f=(int?)a["failures"]??-1;float speed=(float?)a["speedScale"]??float.NaN,ratio=(float?)a["timeRatio"]??float.NaN,risk=(float?)a["risk"]??float.NaN;if(n<0||n>1000000||c<0||f<0||c+f!=n||!Finite(speed)||speed<.5f||speed>1||!Finite(ratio)||ratio<.5f||ratio>3||!Finite(risk)||risk<0||risk>4)throw new InvalidDataException("Invalid line knowledge");t.Arms[i]=new Arm{Attempts=n,Clean=c,Failures=f,SpeedScale=speed,TimeRatio=ratio,Risk=risk};total+=n;}
    if(total!=t.Attempts)throw new InvalidDataException("Turn attempt total mismatch");foreach(string name in new[]{"lastPrediction","lastOutcome"})if(r[name]!=null&&r[name].Type!=JTokenType.Null&&(!(r[name] is JObject)||r[name].ToString().Length>65536))throw new InvalidDataException("Invalid turn evidence");t.LastPrediction=r["lastPrediction"] as JObject;t.LastOutcome=r["lastOutcome"] as JObject;next.Add(key,t);
   }
   turns.Clear();foreach(var p in next)turns.Add(p.Key,p.Value);
  }
  public void ImportShifted(StigTurnKnowledge prior,float offset){foreach(var p in prior.turns){int k=Key(p.Key*25+offset);if(!turns.ContainsKey(k))turns.Add(k,p.Value);}}
 }
 public sealed class StigCleanProgress
 {
  int cell=-1;float entry,previous,cap,seconds,near;bool clean;readonly HashSet<int> rewarded=new HashSet<int>();
  public bool Observe(StigRouteMemory memory,float station,float speed,float ordinary,float dt,bool quality)
  {
   if(float.IsNaN(station)||float.IsInfinity(station)||station<0||float.IsNaN(speed)||float.IsInfinity(speed)||speed<0||float.IsNaN(ordinary)||float.IsInfinity(ordinary)||ordinary<0||dt<=0||dt>.25f)throw new ArgumentException("Invalid clean progress sample");int next=Mathf.FloorToInt(station/25);bool changed=false;
   if(next!=cell)
   {
    if(cell>=0&&next==cell+1&&clean&&station-entry>=21&&seconds>0&&near/seconds>=.6f&&!rewarded.Contains(cell)&&!float.IsPositiveInfinity(cap))
    {changed=memory.RewardCleanCell(cell,cap);if(changed)rewarded.Add(cell);}
    cell=next;entry=station;seconds=near=0;cap=memory.CautionCap(station);clean=station-cell*25<=3;
   }
   float delta=station-previous;if(seconds>0&&(delta<-.25f||delta>Mathf.Max(3,speed*dt*2+1)))clean=false;previous=station;clean&=quality;seconds+=dt;if(speed>=cap*.85f&&ordinary>=cap*1.1f)near+=dt;return changed;
  }
 }
}
