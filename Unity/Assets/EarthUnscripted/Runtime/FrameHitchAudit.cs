using System;using System.IO;using System.Diagnostics;using System.Threading;using Newtonsoft.Json.Linq;using UnityEngine;
namespace EarthUnscripted
{
 // Explicit short QA only. No profiler, per-frame allocations or per-sample IO.
 public sealed class FrameHitchAudit:MonoBehaviour
 {
  public static readonly bool Enabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-earthUnscriptedFrameAudit")>=0;
  static long audioCalls,audioTicks,audioMaximum,audioOverBudget;
  readonly long[] buckets=new long[8];readonly double[] edges={16.7,25,33.4,50,100,250,1000,double.PositiveInfinity};
  long frames,gcAtStart;double total,maximum,last,nextWrite,began;string file;GameSession session;
  [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install()
  {
   if(!Enabled)return;var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedFrameAudit");if(at+1>=args.Length)return;
   var go=new GameObject("Explicit bounded frame audit");UnityEngine.Object.DontDestroyOnLoad(go);var audit=go.AddComponent<FrameHitchAudit>();audit.file=Path.GetFullPath(args[at+1]);
  }
  public static void AudioCompleted(long started,int samples,int channels,int rate)
  {
   if(started==0)return;long ticks=Stopwatch.GetTimestamp()-started;Interlocked.Increment(ref audioCalls);Interlocked.Add(ref audioTicks,ticks);
   long previous=Interlocked.Read(ref audioMaximum);while(ticks>previous){long observed=Interlocked.CompareExchange(ref audioMaximum,ticks,previous);if(observed==previous)break;previous=observed;}
   if(channels>0&&rate>0&&ticks/(double)Stopwatch.Frequency>samples/(double)(channels*rate))Interlocked.Increment(ref audioOverBudget);
  }
  void Update()
  {
   if(!session)session=UnityEngine.Object.FindAnyObjectByType<GameSession>();double now=Time.realtimeSinceStartupAsDouble;
   if(!session||!session.BootReady||session.Menu||Time.timeScale==0){last=0;return;}
   if(last==0){began=last=now;gcAtStart=GC.CollectionCount(0);return;}
   double ms=(now-last)*1000;last=now;total+=ms;maximum=Math.Max(maximum,ms);frames++;
   int bucket=0;while(ms>edges[bucket])bucket++;buckets[bucket]++;
   if(now>=nextWrite){nextWrite=now+5;Save(now);}
  }
  double Percentile(double fraction){long limit=(long)Math.Ceiling(frames*fraction),sum=0;for(int i=0;i<buckets.Length;i++){sum+=buckets[i];if(sum>=limit)return double.IsInfinity(edges[i])?maximum:edges[i];}return maximum;}
  void Save(double now)
  {
   if(string.IsNullOrEmpty(file))return;
   AudioSettings.GetDSPBufferSize(out int dspFrames,out int dspBuffers);
   var j=new JObject{["dspBufferFrames"]=dspFrames,["dspBuffers"]=dspBuffers,["outputSampleRate"]=AudioSettings.outputSampleRate,["scope"]="Explicit short QA; frame gaps include render/present/OS scheduling. Audio measures managed synthesis callback, not complete CoreAudio HAL. GC correlation alone is not causation.",["seconds"]=now-began,["frames"]=frames,["meanFrameMs"]=frames>0?total/frames:0,["maximumFrameGapMs"]=maximum,["p95FrameBucketUpperMs"]=Percentile(.95),["p99FrameBucketUpperMs"]=Percentile(.99),["frameBuckets"]=JArray.FromObject(buckets),["gcCollections"]=GC.CollectionCount(0)-gcAtStart,["audioSynthCalls"]=Interlocked.Read(ref audioCalls),["audioSynthTotalMs"]=Interlocked.Read(ref audioTicks)*1000d/Stopwatch.Frequency,["audioSynthMaximumMs"]=Interlocked.Read(ref audioMaximum)*1000d/Stopwatch.Frequency,["audioSynthOverBudget"]=Interlocked.Read(ref audioOverBudget)};
   string temporary=file+".partial";File.WriteAllText(temporary,j.ToString());if(File.Exists(file))File.Replace(temporary,file,null);else File.Move(temporary,file);
  }
  void OnApplicationQuit(){if(Enabled)Save(Time.realtimeSinceStartupAsDouble);}
 }
}
