using System;using UnityEngine;using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
 public sealed class StigTurnPlan
 {
  public readonly float Apex,Start,End;public readonly int Line;public readonly Vector3[] Points;public readonly float[] Stations,Offsets,Bends,Speeds;public readonly float ModelSeconds,PredictedSeconds;
  public const int LineCount=5;
  public static float Offset(float station,float apex,float sign,int line)
  {
   if(line<0||line>=LineCount)throw new ArgumentException("Unknown turn line");if(line==0)return 0;
   float width=line==1||line==3?.35f:.65f,late=line>=3?6:0;
   float[] s={apex-45,apex-22,apex+late,apex+25,apex+45},v={0,-sign*width,sign*width,-sign*width*.35f,0};
   if(station<=s[0]||station>=s[4])return 0;for(int i=0;i<4;i++)if(station<=s[i+1]){float u=Mathf.InverseLerp(s[i],s[i+1],station);u=u*u*(3-2*u);return Mathf.Lerp(v[i],v[i+1],u);}return 0;
  }
  public static float SignedBend(Vector3 a,Vector3 b,Vector3 c)
  {a.y=b.y=c.y=0;float ab=Vector3.Distance(a,b),bc=Vector3.Distance(b,c),ac=Vector3.Distance(a,c);return ab*bc*ac<.001f?0:2*Vector3.Cross(b-a,c-a).y/(ab*bc*ac);}
  public StigTurnPlan(float apex,float sign,int line,float[] stations,Vector3[] basis,Vector3[] right,float[] low,float[] high,float[] existing,float grip,float skill,float wheelbase,float brake,float acceleration,float speedScale,StigRouteMemory memory)
  {
   if(stations==null||stations.Length<5||stations.Length>96||basis.Length!=stations.Length||right.Length!=stations.Length||low.Length!=stations.Length||high.Length!=stations.Length||existing.Length!=stations.Length||grip<=0||skill<=0||skill>1||wheelbase<=0||brake<=0||acceleration<=0||speedScale<.5f||speedScale>1)throw new ArgumentException("Invalid bounded turn model");
   Apex=apex;Line=line;Start=stations[0];End=stations[stations.Length-1];Stations=(float[])stations.Clone();int n=stations.Length;Points=new Vector3[n];Offsets=new float[n];Bends=new float[n];Speeds=new float[n];
   for(int i=0;i<n;i++){if(i>0&&stations[i]<=stations[i-1]||Mathf.Max(-.75f,low[i])>Mathf.Min(.75f,high[i]))throw new ArgumentException("Invalid turn corridor");Offsets[i]=Mathf.Clamp(existing[i]+Offset(stations[i],apex,sign,line),Mathf.Max(-.75f,low[i]),Mathf.Min(.75f,high[i]));Points[i]=basis[i]+right[i]*Offsets[i];}
   for(int i=1;i<n-1;i++)Bends[i]=SignedBend(Points[i-1],Points[i],Points[i+1]);Bends[0]=Bends[1];Bends[n-1]=Bends[n-2];
   float lateral=grip*1.05f*9.81f*skill;
   for(int i=0;i<n;i++)
   {
    float k=Mathf.Abs(Bends[i]);if(k>Mathf.Tan(30*Mathf.Deg2Rad)/wheelbase*1.02f)throw new ArgumentException("Line exceeds actual steering range");
    float speed=k>.00001f?Mathf.Min(44.704f,Mathf.Sqrt(lateral/k)):44.704f;
    // The actual steering lock decreases with speed; bound the path by that hardware range too.
    if(k>.00001f){float degrees=Mathf.Atan(wheelbase*k)*Mathf.Rad2Deg;speed=Mathf.Min(speed,48*Mathf.Clamp01((30-degrees)/20));}
    Speeds[i]=Mathf.Max(.5f,speed*speedScale);
   }
   // Leave tyre force for propulsion/braking through bends (friction circle).
   for(int i=n-2;i>=0;i--){float lat=Speeds[i+1]*Speeds[i+1]*Mathf.Abs(Bends[i+1]);float available=Mathf.Min(brake,Mathf.Sqrt(Mathf.Max(.01f,lateral*lateral-lat*lat))*.8f);Speeds[i]=Mathf.Min(Speeds[i],Mathf.Sqrt(Speeds[i+1]*Speeds[i+1]+2*available*Vector3.Distance(Points[i],Points[i+1])));}
   for(int i=1;i<n;i++){float lat=Speeds[i-1]*Speeds[i-1]*Mathf.Abs(Bends[i-1]);float available=Mathf.Min(acceleration,Mathf.Sqrt(Mathf.Max(.01f,lateral*lateral-lat*lat))*.65f);Speeds[i]=Mathf.Min(Speeds[i],Mathf.Sqrt(Speeds[i-1]*Speeds[i-1]+2*available*Vector3.Distance(Points[i-1],Points[i])));}
   for(int i=1;i<n;i++){float d=Vector3.Distance(Points[i-1],Points[i]);ModelSeconds+=2*d/Mathf.Max(.5f,Speeds[i-1]+Speeds[i]);float a=memory.Target(stations[i-1],Speeds[i-1],brake),b=memory.Target(stations[i],Speeds[i],brake);PredictedSeconds+=2*d/Mathf.Max(.5f,a+b);}
  }
  public bool Contains(float station)=>station>=Start&&station<=End;
  int Segment(float station){int i=0;while(i<Stations.Length-2&&Stations[i+1]<station)i++;return i;}
  float Blend(float station,float[] values){int i=Segment(station);return Mathf.Lerp(values[i],values[i+1],Mathf.InverseLerp(Stations[i],Stations[i+1],station));}
  public float OffsetAt(float station)=>Contains(station)?Blend(station,Offsets):0;
  public float BendAt(float station)=>Blend(station,Bends);
  public float SpeedAt(float station)=>Blend(station,Speeds);
  public Vector3 ForwardAt(float station){int i=Segment(station);return Vector3.ProjectOnPlane(Points[i+1]-Points[i],Vector3.up).normalized;}
  public JObject Prediction()=>new JObject{["apexMetres"]=Apex,["entryMetres"]=Start,["exitMetres"]=End,["line"]=Line,["widthMetres"]=Line==0?0:Line==1||Line==3?.35:.65,["lateApexMetres"]=Line>=3?6:0,["entryMps"]=Speeds[0],["apexMps"]=SpeedAt(Apex),["modelSeconds"]=ModelSeconds,["predictedSecondsWithCaution"]=PredictedSeconds,["sampleStations"]=JArray.FromObject(Stations),["sampleSpeedsMps"]=JArray.FromObject(Speeds),["sampleOffsetsMetres"]=JArray.FromObject(Offsets)};
 }
}
