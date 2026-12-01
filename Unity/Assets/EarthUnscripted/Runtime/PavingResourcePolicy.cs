using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted
{
    // SOURCE-ONLY PROPOSAL. No Unity, OS sampling, process launch or file IO
    // occurs on import/construction. Installed RAM is not available headroom.
    public sealed class PavingResourceSettings
    {
        public const long MiB=1024L*1024;
        public readonly bool Automatic;
        public readonly int FixedMemoMiB,MaximumMemoMiB,TotalMemoMiB;
        public readonly double TargetFrameMilliseconds,HealthySecondsBeforeGrowth,RecoverySecondsAfterPressure;
        public readonly string Identity;
        PavingResourceSettings(bool automatic,int fixedMiB,int maximumMiB,int totalMiB,double frame,double healthy,double recovery,string identity)
        {Automatic=automatic;FixedMemoMiB=fixedMiB;MaximumMemoMiB=maximumMiB;TotalMemoMiB=totalMiB;TargetFrameMilliseconds=frame;HealthySecondsBeforeGrowth=healthy;RecoverySecondsAfterPressure=recovery;Identity=identity;}
        public static PavingResourceSettings Compatibility128()=>new PavingResourceSettings(false,128,128,128,1000d/60,30,60,"compatibility-fixed128");
        public static PavingResourceSettings ReadExplicit(string path)
        {
            if(!Path.IsPathRooted(path))throw new ArgumentException("Absolute explicit resource settings path required");
            // Capture one bounded byte snapshot. Identity names the exact launched
            // bytes including an optional UTF8 BOM, not normalized decoded text.
            byte[] bytes;
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var buffer=new MemoryStream())
            {
                var chunk=new byte[4096];int count;
                while((count=input.Read(chunk,0,Math.Min(chunk.Length,16385-(int)buffer.Length)))>0)
                {buffer.Write(chunk,0,count);if(buffer.Length>16384)throw new InvalidDataException("Resource settings exceed16KiB");}
                bytes=buffer.ToArray();
            }
            int start=bytes.Length>=3&&bytes[0]==0xef&&bytes[1]==0xbb&&bytes[2]==0xbf?3:0;
            string text=new UTF8Encoding(false,true).GetString(bytes,start,bytes.Length-start);
            return ParseDocument(text,Hash(bytes));
        }
        public static PavingResourceSettings Parse(string text)
        {
            if(text==null)throw new InvalidDataException("Bounded explicit resource settings required");
            return ParseDocument(text,Hash(new UTF8Encoding(false,true).GetBytes(text)));
        }
        static string Hash(byte[] bytes)
        {using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static PavingResourceSettings ParseDocument(string text,string identity)
        {
            if(text==null||Encoding.UTF8.GetByteCount(text)>16384)throw new InvalidDataException("Bounded explicit resource settings required");
            JObject j;using(var r=new JsonTextReader(new StringReader(text))){r.MaxDepth=4;j=JObject.Load(r,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});if(r.Read())throw new InvalidDataException("Trailing resource settings data");}
            string[] keys={"schema","mode","fixedMemoMiB","maximumMemoMiB","totalMemoMiB","targetFrameMilliseconds","healthySecondsBeforeGrowth","recoverySecondsAfterPressure"};
            if(j.Properties().Any(p=>!keys.Contains(p.Name))||keys.Any(k=>j[k]==null))throw new InvalidDataException("Exact schema1 resource settings required");
            int Integer(string key,int minimum,int maximum){var v=j[key];if(v.Type!=JTokenType.Integer)throw new InvalidDataException(key+" must be integer");long n=(long)v;if(n<minimum||n>maximum)throw new InvalidDataException(key+" outside finite limits");return (int)n;}
            double Number(string key,double minimum,double maximum){var v=j[key];if(v.Type!=JTokenType.Float&&v.Type!=JTokenType.Integer)throw new InvalidDataException(key+" must be numeric");double n=(double)v;if(double.IsNaN(n)||double.IsInfinity(n)||n<minimum||n>maximum)throw new InvalidDataException(key+" outside finite limits");return n;}
            if(Integer("schema",1,1)!=1||j["mode"].Type!=JTokenType.String)throw new InvalidDataException("Resource schema/mode");
            string mode=(string)j["mode"];if(mode!="fixed"&&mode!="auto")throw new InvalidDataException("Resource mode fixed or auto required");
            int fixedMiB=Integer("fixedMemoMiB",32,1024),maximum=Integer("maximumMemoMiB",32,1024),total=Integer("totalMemoMiB",32,2048);
            if(fixedMiB>maximum||maximum>total)throw new InvalidDataException("fixed <= per-operation maximum <= total memo ceiling required");
            return new PavingResourceSettings(mode=="auto",fixedMiB,maximum,total,Number("targetFrameMilliseconds",5,100),Number("healthySecondsBeforeGrowth",10,300),Number("recoverySecondsAfterPressure",15,600),identity);
        }
    }
    public enum ResourceMemoryPressure { Unknown,Normal,Warning,Critical }
    public sealed class ResourceObservation
    {
        public readonly double Seconds,FrameP95Milliseconds;
        public readonly long AvailableHeadroomBytes;
        public readonly ResourceMemoryPressure Pressure;
        // -1 means unavailable, never zero memory or "normal" pressure.
        public ResourceObservation(double seconds,double frameP95Milliseconds,long availableHeadroomBytes,ResourceMemoryPressure pressure)
        {Seconds=seconds;FrameP95Milliseconds=frameP95Milliseconds;AvailableHeadroomBytes=availableHeadroomBytes;Pressure=pressure;}
    }
    public sealed class PavingResourceDecision
    {
        public readonly long MemoBytes,TotalMemoBytes;
        public readonly bool BlockNewMemoAdmissions,PauseSpeculativeWork;
        public readonly int RecommendedIndependentCpuJobs;
        public readonly string SettingsIdentity,Reason;
        public readonly long Generation;
        internal PavingResourceDecision(long memo,long total,bool block,bool pause,int jobs,string identity,string reason,long generation)
        {MemoBytes=memo;TotalMemoBytes=total;BlockNewMemoAdmissions=block;PauseSpeculativeWork=pause;RecommendedIndependentCpuJobs=jobs;SettingsIdentity=identity;Reason=reason;Generation=generation;}
    }
    // Main-thread/one-owner controller. Inputs are captured numeric snapshots;
    // background geometry receives only immutable decisions through the broker.
    public sealed class PavingResourceController
    {
        readonly PavingResourceSettings settings;readonly long installed;readonly int cores,tierMiB;
        int currentMiB,slowFrames;double last=-1,healthySince=-1,recoverAfter;long generation;
        public PavingResourceController(PavingResourceSettings settings,long installedBytes,int logicalCores)
        {
            this.settings=settings??throw new ArgumentNullException(nameof(settings));installed=Math.Max(0,installedBytes);cores=Math.Max(1,logicalCores);
            long gib=installed/(1024L*1024*1024);int tier=gib==0?64:gib<=8?64:gib<=16?128:gib<=32?256:512;
            // Memory and CPU are independent controls: a low-core machine can
            // benefit from avoiding recomputation if it has measured RAM room.
            tierMiB=Math.Min(tier,settings.MaximumMemoMiB);currentMiB=settings.Automatic?Math.Min(128,tierMiB):settings.FixedMemoMiB;
        }
        public PavingResourceDecision Observe(ResourceObservation value)
        {
            const long mib=1024L*1024;generation++;
            bool valid=value!=null&&Finite(value.Seconds)&&value.Seconds>=0&&(last<0||value.Seconds>last)&&Enum.IsDefined(typeof(ResourceMemoryPressure),value.Pressure);
            if(!valid)
            {
                healthySince=-1; // Invalid samples cannot count toward sustained recovery/growth.
                return Decision(currentMiB,Math.Max(32,currentMiB),true,true,"invalid-or-nonmonotonic-observation");
            }
            double now=value.Seconds;bool fresh=last<0||now-last<=10;last=now;
            bool headroom=value.AvailableHeadroomBytes>=0,frame=Finite(value.FrameP95Milliseconds)&&value.FrameP95Milliseconds>0;
            bool critical=value.Pressure==ResourceMemoryPressure.Critical;
            bool memoryWarn=value.Pressure==ResourceMemoryPressure.Warning||(headroom&&value.AvailableHeadroomBytes<512*mib);
            if(critical||memoryWarn)
            {
                healthySince=-1;recoverAfter=now+settings.RecoverySecondsAfterPressure;
                if(settings.Automatic)currentMiB=critical?32:Math.Max(32,currentMiB/2);
                // Emergency protection applies even to fixed trials and must be
                // logged as a qualification of that trial, never hidden.
                return Decision(currentMiB,PoolMiB(value),true,true,critical?"critical-memory-pressure":"memory-pressure-backoff");
            }
            bool slow=frame&&value.FrameP95Milliseconds>settings.TargetFrameMilliseconds*1.3;
            slowFrames=slow?slowFrames+1:0;
            bool cpuBackoff=slowFrames>=3;
            bool healthy=fresh&&headroom&&frame&&value.Pressure==ResourceMemoryPressure.Normal&&!slow&&now>=recoverAfter;
            if(!healthy)healthySince=-1;else if(healthySince<0)healthySince=now;
            int pool=PoolMiB(value);int desired=Math.Min(tierMiB,pool);
            if(settings.Automatic)
            {
                // A headroom ceiling can reduce future admission; active memo
                // ownership is not evicted. Frame pressure alone does not shrink
                // the memo: that could increase expensive recomputation.
                if(headroom&&pool<currentMiB)currentMiB=Math.Max(32,pool);
                if(healthySince>=0&&now-healthySince>=settings.HealthySecondsBeforeGrowth&&currentMiB<desired)
                {currentMiB=Math.Min(desired,currentMiB*2);healthySince=now;}
            }
            else
            {
                currentMiB=settings.FixedMemoMiB;
                if(pool<currentMiB)return Decision(currentMiB,pool,true,true,"fixed-trial-headroom-veto");
            }
            bool unknown=!fresh||!headroom||!frame||value.Pressure==ResourceMemoryPressure.Unknown;
            return Decision(currentMiB,pool,false,cpuBackoff||now<recoverAfter,cpuBackoff?"frame-pressure-no-growth":unknown?"unknown-metrics-no-growth":settings.Automatic?"automatic-observed-budget":"fixed-measured-trial");
        }
        int PoolMiB(ResourceObservation v)
        {
            long mib=1024L*1024;long cap=settings.TotalMemoMiB;
            if(installed>0)cap=Math.Min(cap,Math.Max(32,installed/(16*mib)));
            if(v.AvailableHeadroomBytes>=0)cap=Math.Min(cap,Math.Max(32,v.AvailableHeadroomBytes/(8*mib)));
            return (int)Math.Max(32,cap);
        }
        PavingResourceDecision Decision(int memo,int pool,bool block,bool pause,string reason)
        {
            int jobs=Math.Max(1,Math.Min(4,cores-Math.Max(2,cores/4)));
            if(pause)jobs=0;
            return new PavingResourceDecision(Math.Min(memo,pool)*PavingResourceSettings.MiB,pool*PavingResourceSettings.MiB,block,pause,jobs,settings.Identity,reason,generation);
        }
        static bool Finite(double v)=>!double.IsNaN(v)&&!double.IsInfinity(v);
    }
}
