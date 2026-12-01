using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Clipper2Lib;
using EarthUnscripted.ClipperHelper;
using Newtonsoft.Json.Linq;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted.Editor
{
    // Root-authored staged actual memo/lease fixture. UNRUN until isolated Unity execution.
    // Fixed128(default/explicit),256,512; accounted retention, not OS memory or speed.
    public static class SHMemoLeaseContracts
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static readonly Type MT=typeof(W).GetNestedType("PavingOperationMemo",BindingFlags.NonPublic);
        static readonly Type WT=typeof(W).GetNestedType("PavingGlobalClipData",BindingFlags.NonPublic);
        static readonly FieldInfo Active=typeof(W).GetField("activePavingOperationMemo",F);
        static int checks;
        static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("SH: "+why);checks++;}
        static long Num(object memo,string name)=>Convert.ToInt64(MT.GetField(name,F).GetValue(memo));
        static int Count(object memo,string name)=>((ICollection)MT.GetField(name,F).GetValue(memo)).Count;
        static string Sha(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
        static PathsD Subject(int i)
        {
            var p=new PathD(10000);p.Add(new PointD(i+1,0));
            for(int j=1;j<10000;j++)p.Add(new PointD(0,0));
            // Only two distinct points: actual closed Difference is empty.
            return new PathsD{p};
        }
        static PathsD Diff(object wrapper,PathsD subject)=>(PathsD)WT.GetMethod("Difference",F).Invoke(wrapper,new object[]{subject});
        static void Empty(PathsD p,string why)=>Need(p!=null&&p.Count==0,why);
        static JObject Snapshot(object memo)=>new JObject{
            ["retained"]=Num(memo,"retained"),["peak"]=Num(memo,"peak"),["hits"]=Num(memo,"hits"),
            ["misses"]=Num(memo,"misses"),["stores"]=Num(memo,"stores"),["declines"]=Num(memo,"declines"),
            ["entries"]=Num(memo,"entryCount"),["contexts"]=Count(memo,"contexts")};
        public static void Run()
        {
            checks=0;
            var args=Environment.GetCommandLineArgs();int pos=Array.IndexOf(args,"-shMemoLeaseSpec");
            if(pos<0||pos+1>=args.Length)throw new InvalidDataException("QL requires -shMemoLeaseSpec");
            var specPath=Path.GetFullPath(args[pos+1]);var spec=JObject.Parse(File.ReadAllText(specPath));
            int reportAt=Array.IndexOf(args,"-earthCandidateReport");if(reportAt<0||reportAt+1>=args.Length)throw new InvalidDataException("SH requires fresh explicit report output");
            string output=Path.GetFullPath(args[reportAt+1]);if(!output.StartsWith("/private/tmp/earth33-CA-coordinator/",StringComparison.Ordinal))throw new InvalidDataException("Private report output only");
            if(File.Exists(output))throw new IOException("QL refuses existing result");
            var report=new JObject{["passed"]=false,["scope"]="Actual private production Difference wrapper and active per-operation memo, helper OFF; degenerate-empty output, capacity and disposal contract only. Includes actual one-owner lease, nested denied memo and owned disposal. No ExecuteFalse boolean, helper, native, OS pressure or speed claim.",
                ["fixtureSha256"]=spec["fixtureSha256"],["expectedRuntimeSource"]=spec["runtimeSource"],["expectedBudgetBytes"]=spec["expectedBudgetBytes"]};
            object memo=null,wrapper=null;bool installed=false;int exit=1;
            try
            {
                Need(!Application.isPlaying,"fresh nonplaying Editor required");
                var actualIdentity=JObject.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"))));Need((string)actualIdentity["sharedSource"]==(string)spec["runtimeSource"],"actual current source identity");
                Need(MT!=null&&WT!=null&&Active!=null,"real production fields available");
                Need(Active.GetValue(null)==null,"no preexisting active memo");
                Need(ClipperHelperAdmission.Config==null,"helper OFF, no admission config");
                Need(W.PavingWorkObserver==null,"no work observer");
                foreach(string name in new[]{"JunctionPavingDifferenceProof","JunctionPavingIntersectionProof","JunctionPavingIntersectionInputsObserver","JunctionPavingPhaseObserver"})
                    Need(typeof(W).GetField(name,F).GetValue(null)==null,"no active proof/observer "+name);
                var pins=(JArray)spec["sourcePins"];Need(pins!=null&&pins.Count>=8,"complete reviewed source pins required");
                foreach(JObject pin in pins)Need(Sha(File.ReadAllBytes((string)pin["path"]))==(string)pin["sha256"],"source pin "+(string)pin["path"]);
                Need(Sha(File.ReadAllBytes((string)spec["fixturePath"]))==(string)spec["fixtureSha256"],"fixture pin");
                long budget=(long)spec["expectedBudgetBytes"];
                Need(budget==128L*1024*1024||budget==256L*1024*1024||budget==512L*1024*1024,"reviewed fixed trial budget only");
                Need(!PavingMemoBudgetBroker.HasActiveLease&&PavingMemoBudgetBroker.ReservedAccountedCapacityBytes==0,"clean process broker required");
                bool compatibility=(bool)spec["compatibilityDefault"];
                if(!compatibility)
                {
                    var settings=PavingResourceSettings.Parse(((JObject)spec["resourceSettings"]).ToString());
                    Need(!settings.Automatic&&settings.FixedMemoMiB*PavingResourceSettings.MiB==budget&&settings.TotalMemoMiB==settings.FixedMemoMiB&&settings.MaximumMemoMiB==settings.FixedMemoMiB,"fixed memo settings match declared case");
                    var policy=new PavingResourceController(settings,128L*1024*1024*1024,16);
                    PavingMemoBudgetBroker.Publish(policy.Observe(new ResourceObservation(0,-1,-1,ResourceMemoryPressure.Unknown)));
                    report["settingsIdentity"]=settings.Identity;
                }
                else Need(budget==128L*1024*1024&&PavingMemoBudgetBroker.Current.SettingsIdentity=="compatibility-fixed128","actual no-config compatibility decision");
                Need(PavingMemoBudgetBroker.Current.MemoBytes==budget,"actual broker decision equals selected budget");
                memo=Activator.CreateInstance(MT,true);Active.SetValue(null,memo);installed=true;
                Need((long)MT.GetProperty("CurrentAdmissionLimitBytes",F).GetValue(memo)==budget&&PavingMemoBudgetBroker.ReservedAccountedCapacityBytes==budget,"actual selected lease budget and global accounting");
                report["configuredLimitBytes"]=PavingMemoBudgetBroker.Current.MemoBytes;
                wrapper=WT.GetConstructor(F,null,new[]{typeof(PathsD),typeof(PathsD)},null).Invoke(new object[]{new PathsD(),new PathsD()});
                var caller=Subject(0);var first=Diff(wrapper,caller);Empty(first,"first actual Difference empty");
                Need(Num(memo,"stores")==1,"first result actually stored");
                // Mutating the returned empty list cannot poison the cache.
                first.Add(new PathD{new PointD(77,88)});
                // Mutate caller raw operand; retained clone of original must survive.
                caller[0][0]=new PointD(0.125,0);
                long hits=Num(memo,"hits");Empty(Diff(wrapper,Subject(0)),"stored raw snapshot remains original");
                Need(Num(memo,"hits")==hits+1,"real original-key hit, defensive result clone");
                long misses=Num(memo,"misses");Empty(Diff(wrapper,caller),"mutated raw input recomputes empty");
                Need(Num(memo,"misses")==misses+1,"raw mutation misses even same filled set");
                Need(caller[0][0].x==0.125&&caller[0].Count==10000,"caller input unmodified");
                // A second actual memo must execute ordinary clipping without
                // retaining entries or releasing the first owner's grant.
                object nested=null,nestedWrapper=null;
                try
                {
                    nested=Activator.CreateInstance(MT,true);Active.SetValue(null,nested);
                    Need((long)MT.GetProperty("CurrentAdmissionLimitBytes",F).GetValue(nested)==0,"nested actual memo denied lease");
                    nestedWrapper=WT.GetConstructor(F,null,new[]{typeof(PathsD),typeof(PathsD)},null).Invoke(new object[]{new PathsD(),new PathsD()});
                    Empty(Diff(nestedWrapper,Subject(5)),"denied nested memo computes original empty result");
                    Need(Num(nested,"stores")==0&&Num(nested,"retained")==0&&Count(nested,"contexts")==0,"denied nested memo retains nothing");
                }
                finally
                {
                    try{if(nestedWrapper!=null)((IDisposable)nestedWrapper).Dispose();}
                    finally{try{if(nested!=null){((IDisposable)nested).Dispose();((IDisposable)nested).Dispose();}}finally{Active.SetValue(null,memo);}}
                }
                Need(PavingMemoBudgetBroker.HasActiveLease&&PavingMemoBudgetBroker.ReservedAccountedCapacityBytes==budget,"nested disposal preserves outer lease");
                long before=Num(memo,"declines");int attempted=0;
                for(int i=1;i<=2000;i++)
                {
                    Empty(Diff(wrapper,Subject(i)),"actual unique degenerate Difference empty");attempted++;
                    Need(Num(memo,"peak")<=budget&&Num(memo,"retained")<=budget,"accounted budget stays bounded");
                    if(Num(memo,"declines")>before)break;
                }
                Need(Num(memo,"declines")>before,"bounded workload reaches actual byte-capacity decline");
                Need(Num(memo,"entryCount")<32768&&Count(memo,"contexts")==1,"not entry/context hard-cap exhaustion");
                hits=Num(memo,"hits");Empty(Diff(wrapper,Subject(0)),"retained key still empty after saturation");
                Need(Num(memo,"hits")==hits+1,"hit survives full admission budget");
                report["attemptedUniqueAfterTwoSeedKeys"]=attempted;report["beforeDispose"]=Snapshot(memo);
                Need(ClipperHelperAdmission.Config==null,"helper remains OFF");
                exit=0;
            }
            catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;report["error"]=e.ToString();exit=1;}
            finally
            {
                try
                {
                    if(wrapper!=null)((IDisposable)wrapper).Dispose();
                }
                catch(Exception e){report["wrapperDisposeError"]=e.ToString();exit=1;}
                try
                {
                    if(memo!=null)
                    {
                        ((IDisposable)memo).Dispose();
                        Need(Count(memo,"entries")==0&&Count(memo,"contexts")==0&&Num(memo,"retained")==0,"actual memo ownership released");
                        ((IDisposable)memo).Dispose();
                        Need(!PavingMemoBudgetBroker.HasActiveLease&&PavingMemoBudgetBroker.ReservedAccountedCapacityBytes==0,"actual memo Dispose twice releases owned global lease");
                        report["afterDispose"]=Snapshot(memo);
                    }
                }
                catch(Exception e){report["memoDisposeError"]=e.ToString();exit=1;}
                finally{if(installed)Active.SetValue(null,null);PavingMemoBudgetBroker.ResetCompatibility();}
                report["activeMemoRestored"]=Active!=null&&Active.GetValue(null)==null;
                if(installed&&!(bool)report["activeMemoRestored"])exit=1;
                report["checks"]=checks;report["passed"]=exit==0;
                File.WriteAllText(output,report.ToString());
                UnityEditor.EditorApplication.Exit(exit);
            }
        }
    }
}
