using System;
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
    // SOURCE-ONLY proposal. Run unchanged against independently pinned baseline
    // and candidate installations. Calls the real private production wrapper.
    public static class QFDifferenceDeferralContracts
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static readonly Type WrapperType=typeof(W).GetNestedType("PavingGlobalClipData",BindingFlags.NonPublic);
        static readonly Type MemoType=typeof(W).GetNestedType("PavingOperationMemo",BindingFlags.NonPublic);
        static readonly FieldInfo ActiveMemo=typeof(W).GetField("activePavingOperationMemo",F);
        static readonly FieldInfo Proof=typeof(W).GetField("JunctionPavingDifferenceProof",F);
        static int checks;
        static void Need(bool ok,string reason){if(!ok)throw new InvalidDataException("QF: "+reason);checks++;}
        static Exception Unwrap(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;return e;}
        static string Sha(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static PathsD Clone(PathsD paths)=>paths==null?null:new PathsD(paths.Select(p=>p==null?null:new PathD(p)));
        static PathsD Rect(double x1,double y1,double x2,double y2)=>new PathsD{new PathD{new PointD(x1,y1),new PointD(x2,y1),new PointD(x2,y2),new PointD(x1,y2)}};
        static string Ordered(PathsD paths)
        {
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream))
            {
                writer.Write(paths==null?-1:paths.Count);
                if(paths!=null)foreach(var p in paths){writer.Write(p==null?-1:p.Count);if(p!=null)foreach(var v in p){writer.Write(BitConverter.DoubleToInt64Bits(v.x));writer.Write(BitConverter.DoubleToInt64Bits(v.y));}}
                writer.Flush();return Sha(stream.ToArray());
            }
        }
        sealed class ReferenceEngine:ClipperD
        {
            internal ReferenceEngine():base(3){}
            internal void Attach(ReuseableDataContainer64 data)=>AddReuseableData(data);
        }
        // Frozen original AddSubject -> lazy preparation -> AddGlobalClip ->
        // Execute. This supplies an independent oracle; actual calls below go
        // through PavingGlobalClipData.Difference, not this oracle alone.
        sealed class Original
        {
            internal readonly Lazy<ReuseableDataContainer64> data;
            internal bool? executeSucceeded;
            internal Original(PathsD clips){data=new Lazy<ReuseableDataContainer64>(()=>{var prepared=new ReuseableDataContainer64();if(clips!=null)prepared.AddPaths(Clipper.ScalePaths64(clips,1000),PathType.Clip,false);return prepared;});}
            internal PathsD Difference(PathsD subject){var solution=new PathsD();var engine=new ReferenceEngine();engine.AddSubject(subject);engine.Attach(data.Value);executeSucceeded=engine.Execute(ClipType.Difference,FillRule.NonZero,solution);return solution;}
        }
        sealed class Actual:IDisposable
        {
            internal readonly object value;
            internal Actual(PathsD clips){value=WrapperType.GetConstructor(F,null,new[]{typeof(PathsD),typeof(PathsD)},null).Invoke(new object[]{clips,new PathsD()});}
            internal Lazy<ReuseableDataContainer64> Data=>(Lazy<ReuseableDataContainer64>)WrapperType.GetField("data",F).GetValue(value);
            internal PathsD Difference(PathsD subject)=>(PathsD)WrapperType.GetMethod("Difference",F).Invoke(value,new object[]{subject});
            public void Dispose()=>((IDisposable)value).Dispose();
        }
        sealed class Outcome
        {
            internal PathsD output;internal Exception error;
            internal static Outcome Capture(Func<PathsD> call){try{return new Outcome{output=call()};}catch(Exception e){return new Outcome{error=Unwrap(e)};}}
            internal JObject Json()=>new JObject{["outputSha256"]=error==null?Ordered(output):null,["exceptionType"]=error?.GetType().FullName,["exceptionMessage"]=error?.Message,["exceptionHResult"]=error==null?JValue.CreateNull():new JValue(error.HResult)};
        }
        static void Same(Outcome expected,Outcome actual,string name)
        {
            Need((expected.error==null)==(actual.error==null),name+" success/exception agrees");
            if(expected.error!=null){Need(expected.error.GetType()==actual.error.GetType(),name+" exception type");Need(expected.error.Message==actual.error.Message,name+" exception message");Need(expected.error.HResult==actual.error.HResult,name+" exception HResult");}
            else Need(Ordered(expected.output)==Ordered(actual.output),name+" exact ordered output doubles");
        }
        sealed class Vector
        {
            internal string name;internal Func<PathsD> subject,clips;
            internal Vector(string n,Func<PathsD> s,Func<PathsD> c){name=n;subject=s;clips=c;}
        }
        static IEnumerable<Vector> Vectors()
        {
            Func<PathsD> subject=()=>Rect(-3,-3,3,3),clip=()=>Rect(-1,-1,1,1);
            yield return new Vector("ordinary-hole",subject,clip);
            yield return new Vector("null-subject",()=>null,clip);
            yield return new Vector("null-subject-path",()=>new PathsD{null},clip);
            yield return new Vector("null-clip-original-empty-semantics",subject,()=>null);
            yield return new Vector("null-clip-path",subject,()=>new PathsD{null});
            yield return new Vector("both-null-paths-subject-first",()=>new PathsD{null},()=>new PathsD{null});
            yield return new Vector("null-subject-invalid-clip-subject-first",()=>null,()=>new PathsD{null});
            yield return new Vector("empty",()=>new PathsD(),()=>new PathsD());
            yield return new Vector("empty-paths",()=>new PathsD{new PathD()},()=>new PathsD{new PathD()});
            yield return new Vector("one-two-point",()=>new PathsD{new PathD{new PointD(0,0)},new PathD{new PointD(1,0),new PointD(2,0)}},clip);
            yield return new Vector("duplicate-closed",()=>new PathsD{new PathD{new PointD(-3,-3),new PointD(-3,-3),new PointD(3,-3),new PointD(3,3),new PointD(-3,3),new PointD(-3,-3)}},clip);
            yield return new Vector("self-intersection",()=>new PathsD{new PathD{new PointD(-3,-3),new PointD(3,3),new PointD(-3,3),new PointD(3,-3)}},clip);
            yield return new Vector("nested-winding",()=>{var p=subject();var h=Rect(-2,-2,2,2)[0];h.Reverse();p.Add(h);return p;},clip);
            yield return new Vector("millimetre-rounding",()=>Rect(-.00051,-.0005,.00049,.00051),()=>Rect(-.00049,-.00051,.00051,.00049));
            yield return new Vector("negative-million",()=>Rect(-1000000,-1000000,-999990,-999990),()=>Rect(-999999,-999999,-999998,-999998));
            foreach(double number in new[]{double.NaN,double.PositiveInfinity,double.NegativeInfinity,double.MaxValue,-double.MaxValue,1e20,-1e20})
            {
                double n=number;string label=BitConverter.DoubleToInt64Bits(n).ToString("x16");
                // One-point exceptional-coordinate paths avoid inventing a
                // rejection rule or feeding a huge pathological polygon scan.
                yield return new Vector("special-subject-"+label,()=>new PathsD{new PathD{new PointD(n,0)}},clip);
                yield return new Vector("special-clip-"+label,subject,()=>new PathsD{new PathD{new PointD(n,0)}});
            }
            yield return new Vector("over-memo-vertex-cap",()=>new PathsD{new PathD(Enumerable.Repeat(new PointD(0,0),250001))},clip);
            yield return new Vector("over-memo-path-cap",subject,()=>new PathsD(Enumerable.Range(0,83334).Select(_=>new PathD())));
        }
        static void Basic(JArray results)
        {
            foreach(var vector in Vectors())
            {
                var actualSubject=vector.subject();var actualClip=vector.clips();var expectedSubject=Clone(actualSubject);var expectedClip=Clone(actualClip);
                string subjectBefore=Ordered(actualSubject),clipBefore=Ordered(actualClip);
                var original=new Original(expectedClip);var expected=Outcome.Capture(()=>original.Difference(expectedSubject));
                using(var actual=new Actual(actualClip))
                {
                    var observed=Outcome.Capture(()=>actual.Difference(actualSubject));
                    // Append before assertions so a failing comparison retains
                    // both raw outcomes and the exact vector identity.
                    results.Add(new JObject{["name"]=vector.name,["expected"]=expected.Json(),["actual"]=observed.Json(),["referenceExecuteSucceeded"]=original.executeSucceeded.HasValue?new JValue(original.executeSucceeded.Value):JValue.CreateNull(),["lazyCreated"]=actual.Data.IsValueCreated});
                    Same(expected,observed,vector.name);
                    Need(original.data.IsValueCreated==actual.Data.IsValueCreated,vector.name+" same lazy preparation success/state");
                    Need(subjectBefore==Ordered(actualSubject)&&clipBefore==Ordered(actualClip),vector.name+" actual does not mutate caller operands");
                }
            }
        }
        static long MemoCounter(object memo,string name)=>(long)MemoType.GetField(name,F).GetValue(memo);
        static void SnapshotAndMemo(JObject results)
        {
            object memo=Activator.CreateInstance(MemoType,true);ActiveMemo.SetValue(null,memo);
            try
            {
                var subject=Rect(-3,-3,3,3);var clips=Rect(-1,-1,1,1);var expectedSubject=Clone(subject);var expectedClip=Clone(clips);var original=new Original(expectedClip);
                using(var actual=new Actual(clips))
                {
                    Action<string> compare=name=>Same(Outcome.Capture(()=>original.Difference(expectedSubject)),Outcome.Capture(()=>actual.Difference(subject)),name);
                    compare("memo-initial");Need(actual.Data.IsValueCreated,"first query prepares lazy graph");Need(MemoCounter(memo,"stores")>0,"real wrapper stored original-mono memo result");
                    long hits=MemoCounter(memo,"monoHits");compare("memo-repeat");Need(MemoCounter(memo,"monoHits")>hits,"real wrapper repeats via original-mono memo hit");
                    var returned=actual.Difference(subject);Need(returned.Count>0&&returned[0].Count>0,"returned-mutation fixture has geometry");var point=returned[0][0];point.x+=123;returned[0][0]=point;
                    compare("returned-output-mutation");
                    long misses=MemoCounter(memo,"misses");hits=MemoCounter(memo,"hits");var saved=subject[0][0];point=saved;point.x+=.0000001;subject[0][0]=point;expectedSubject[0][0]=point;
                    compare("submillimetre-subject-mutation");Need(MemoCounter(memo,"misses")>misses&&MemoCounter(memo,"hits")==hits,"raw subject bit mutation is a miss despite possible identical rounded output");
                    subject[0][0]=saved;expectedSubject[0][0]=saved;
                    // Both original and actual have already frozen their lazy
                    // clip graph; changing raw clips must not rebuild that graph.
                    var clipSaved=clips[0][0];point=clipSaved;point.x+=.125;clips[0][0]=point;expectedClip[0][0]=point;
                    long declines=MemoCounter(memo,"declines");compare("frozen-global-snapshot-after-raw-mutation");Need(MemoCounter(memo,"declines")>declines,"raw global mutation declines memo context");
                    clips[0][0]=clipSaved;expectedClip[0][0]=clipSaved;compare("restored-raw-context");
                    var actualRawPath=clips[0];var expectedRawPath=expectedClip[0];clips[0]=null;expectedClip[0]=null;
                    compare("frozen-global-snapshot-after-null-raw-path");
                    clips[0]=actualRawPath;expectedClip[0]=expectedRawPath;
                    clips.Add(null);expectedClip.Add(null);compare("frozen-global-snapshot-after-raw-list-append");clips.RemoveAt(clips.Count-1);expectedClip.RemoveAt(expectedClip.Count-1);
                    Same(Outcome.Capture(()=>original.Difference(null)),Outcome.Capture(()=>actual.Difference(null)),"invalid-subject-after-valid-global-preparation");
                    results["hits"]=MemoCounter(memo,"hits");results["misses"]=MemoCounter(memo,"misses");results["stores"]=MemoCounter(memo,"stores");results["declines"]=MemoCounter(memo,"declines");
                }
            }
            finally{ActiveMemo.SetValue(null,null);((IDisposable)memo).Dispose();}
        }
        sealed class ProofSentinel:Exception{internal ProofSentinel():base("QF proof sentinel"){} }
        static void ProofPath(JObject result)
        {
            var clips=Rect(-1,-1,1,1);var subject=Rect(-3,-3,3,3);int callbacks=0;
            using(var actual=new Actual(clips))
            {
                var sentinel=Rect(10,10,11,11);
                Func<PathsD,PathsD,PathsD> callback=(s,c)=>{callbacks++;Need(actual.Data.IsValueCreated,"proof callback follows full lazy preparation");Need(ReferenceEquals(s,subject)&&ReferenceEquals(c,clips),"proof receives original raw operand references");return sentinel;};
                Proof.SetValue(null,callback);
                try{Need(ReferenceEquals(actual.Difference(subject),sentinel),"actual wrapper returns proof result directly");Need(callbacks==1,"proof called exactly once");}
                finally{Proof.SetValue(null,null);}
            }
            using(var actual=new Actual(new PathsD{null}))
            {
                Proof.SetValue(null,new Func<PathsD,PathsD,PathsD>((s,c)=>{callbacks++;return new PathsD();}));
                try{var observed=Outcome.Capture(()=>actual.Difference(null));var original=new Original(new PathsD{null});Same(Outcome.Capture(()=>original.Difference(null)),observed,"proof-null-subject-first");Need(callbacks==1&&!actual.Data.IsValueCreated,"invalid subject fails before graph preparation and callback");}
                finally{Proof.SetValue(null,null);}
            }
            using(var actual=new Actual(new PathsD{null}))
            {
                Proof.SetValue(null,new Func<PathsD,PathsD,PathsD>((s,c)=>{callbacks++;return new PathsD();}));
                try{var original=new Original(new PathsD{null});Same(Outcome.Capture(()=>original.Difference(subject)),Outcome.Capture(()=>actual.Difference(subject)),"proof-invalid-clip");Need(callbacks==1,"invalid clip fails before callback");}
                finally{Proof.SetValue(null,null);}
            }
            using(var actual=new Actual(clips))
            {
                var sentinel=new ProofSentinel();Proof.SetValue(null,new Func<PathsD,PathsD,PathsD>((s,c)=>throw sentinel));
                try{var observed=Outcome.Capture(()=>actual.Difference(subject));Need(ReferenceEquals(observed.error,sentinel),"proof callback exception propagates unchanged");Need(actual.Data.IsValueCreated,"throwing proof follows lazy preparation");}
                finally{Proof.SetValue(null,null);}
            }
            result["callbacksBeforeThrowingProof"]=callbacks;result["attachmentOrderObservable"]=false;
        }
        public static void Run()
        {
            string specPath=null;var args=Environment.GetCommandLineArgs();for(int i=0;i<args.Length-1;i++)if(args[i]=="-earthQFDifferenceSpec")specPath=args[++i];
            if(specPath==null)throw new ArgumentException("Explicit -earthQFDifferenceSpec required");
            var spec=JObject.Parse(File.ReadAllText(specPath));string output=Path.Combine(Path.GetDirectoryName(specPath),"report.json");if(File.Exists(output))throw new IOException("Refuse to overwrite prior QF report");
            var report=new JObject{["passed"]=false,["label"]=spec["label"],["helperCovered"]=false,["nativePerformanceCovered"]=false,["scope"]="Actual private production Difference wrapper versus original subject-first prepared-graph reference, managed mode only"};
            checks=0;
            try
            {
                Need((string)spec["label"]=="baseline"||(string)spec["label"]=="candidate","explicit baseline/candidate label");
                string source=Path.Combine(Application.dataPath,"AutomaticWorldRuntime/JunctionPaving.cs");string hash=Sha(File.ReadAllBytes(source));report["junctionPavingSha256"]=hash;Need(hash==(string)spec["junctionPavingSha256"],"actual source bytes match run pin");
                var dependencies=(JObject)spec["dependencySha256"]??throw new InvalidDataException("Explicit dependency pins required");var actualDependencies=new JObject();report["dependencySha256"]=actualDependencies;
                foreach(var dependency in dependencies.Properties()){string value=Sha(File.ReadAllBytes(Path.Combine(Application.dataPath,dependency.Name)));actualDependencies[dependency.Name]=value;Need(value==(string)dependency.Value,"dependency pin "+dependency.Name);}
                var identity=JObject.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"))));report["runtimeSource"]=identity["sharedSource"];report["geometryIdentity"]=identity["geometryIdentity"];
                Need(WrapperType!=null&&MemoType!=null&&ActiveMemo!=null&&Proof!=null,"actual production private contract surface exists");
                Need(ClipperHelperAdmission.Config==null&&!RuntimeFactory.HasActiveOwner,"managed-only fixture requires no configured/active helper");Need(ActiveMemo.GetValue(null)==null,"no prior active operation memo");Need(W.PavingWorkObserver==null,"no prior paving work observer");
                foreach(string name in new[]{"JunctionPavingPhaseObserver","JunctionPavingDifferenceProof","JunctionPavingIntersectionProof","JunctionPavingIntersectionInputsObserver"})Need(typeof(W).GetField(name,F).GetValue(null)==null,"no prior hook "+name);
                var before=ClipperHelperAdmission.CaptureReport();var vectors=new JArray();report["vectors"]=vectors;Basic(vectors);
                var memo=new JObject();report["actualWrapperMemo"]=memo;SnapshotAndMemo(memo);var proof=new JObject();report["proofPath"]=proof;ProofPath(proof);
                var after=ClipperHelperAdmission.CaptureReport();Need((long)before["actualQueries"]==(long)after["actualQueries"]&&!RuntimeFactory.HasActiveOwner,"managed fixture issued no helper query or owned process");
                Need(ActiveMemo.GetValue(null)==null&&Proof.GetValue(null)==null,"fixture-owned memo/proof hooks restored");report["helperBefore"]=before;report["helperAfter"]=after;report["passed"]=true;
            }
            catch(Exception e){report["exception"]=Unwrap(e).ToString();UnityEngine.Debug.LogException(Unwrap(e));}
            finally{report["checks"]=checks;File.WriteAllText(output,report.ToString());UnityEngine.Debug.Log("QF DIFFERENCE CONTRACT "+report);}
            UnityEditor.EditorApplication.Exit((bool)report["passed"]?0:1);
        }
    }
}
