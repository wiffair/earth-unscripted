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
    // Unapproved staged Editor fixture. No execution authority; root runs this
    // serially in a fresh compiled private Editor on BOTH 64 and 128 variants.
    public static class QLMemoBudgetContracts
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static readonly Type MT=typeof(W).GetNestedType("PavingOperationMemo",BindingFlags.NonPublic);
        static readonly Type WT=typeof(W).GetNestedType("PavingGlobalClipData",BindingFlags.NonPublic);
        static readonly FieldInfo Active=typeof(W).GetField("activePavingOperationMemo",F);
        static int checks;
        static void Need(bool ok,string why){if(!ok)throw new InvalidDataException("QL: "+why);checks++;}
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
            var args=Environment.GetCommandLineArgs();int pos=Array.IndexOf(args,"-qlMemoBudgetSpec");
            if(pos<0||pos+1>=args.Length)throw new InvalidDataException("QL requires -qlMemoBudgetSpec");
            var specPath=Path.GetFullPath(args[pos+1]);var spec=JObject.Parse(File.ReadAllText(specPath));
            string output=Path.Combine(Path.GetDirectoryName(specPath),"result.json");
            if(File.Exists(output))throw new IOException("QL refuses existing result");
            var report=new JObject{["passed"]=false,["scope"]="Actual private production Difference wrapper and active per-operation memo, helper OFF; degenerate-empty output, capacity and disposal contract only. No ExecuteFalse boolean, helper, native or speed claim.",
                ["fixtureSha256"]=spec["fixtureSha256"],["expectedRuntimeSource"]=spec["runtimeSource"],["expectedBudgetBytes"]=spec["expectedBudgetBytes"]};
            object memo=null,wrapper=null;bool installed=false;int exit=1;
            try
            {
                Need(!Application.isPlaying,"fresh nonplaying Editor required");
                Need(MT!=null&&WT!=null&&Active!=null,"real production fields available");
                Need(Active.GetValue(null)==null,"no preexisting active memo");
                Need(ClipperHelperAdmission.Config==null,"helper OFF, no admission config");
                Need(W.PavingWorkObserver==null,"no work observer");
                foreach(string name in new[]{"JunctionPavingDifferenceProof","JunctionPavingIntersectionProof","JunctionPavingIntersectionInputsObserver","JunctionPavingPhaseObserver"})
                    Need(typeof(W).GetField(name,F).GetValue(null)==null,"no active proof/observer "+name);
                var pins=(JArray)spec["sourcePins"];Need(pins!=null&&pins.Count>=8,"complete reviewed source pins required");
                foreach(JObject pin in pins)Need(Sha(File.ReadAllBytes((string)pin["path"]))==(string)pin["sha256"],"source pin "+(string)pin["path"]);
                Need(Sha(File.ReadAllBytes((string)spec["fixturePath"]))==(string)spec["fixtureSha256"],"fixture pin");
                long budget=Convert.ToInt64(MT.GetField("MaximumBytes",F).GetRawConstantValue());
                Need(budget==(long)spec["expectedBudgetBytes"]&&(budget==64L*1024*1024||budget==128L*1024*1024),"actual compiled finite budget matches case");
                memo=Activator.CreateInstance(MT,true);Active.SetValue(null,memo);installed=true;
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
                long before=Num(memo,"declines");int attempted=0;
                for(int i=1;i<=600;i++)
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
                        report["afterDispose"]=Snapshot(memo);
                    }
                }
                catch(Exception e){report["memoDisposeError"]=e.ToString();exit=1;}
                finally{if(installed)Active.SetValue(null,null);}
                report["activeMemoRestored"]=Active!=null&&Active.GetValue(null)==null;
                if(installed&&!(bool)report["activeMemoRestored"])exit=1;
                report["checks"]=checks;report["passed"]=exit==0;
                File.WriteAllText(output,report.ToString());
                UnityEditor.EditorApplication.Exit(exit);
            }
        }
    }
}
