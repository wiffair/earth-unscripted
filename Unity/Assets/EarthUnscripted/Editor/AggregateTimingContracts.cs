using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Coordinator-owned isolated Editor diagnostic contracts only. Authored fixtures
    // may reset private bounded accumulator storage; no game/profile/cache is opened.
    public static class AggregateTimingContracts
    {
        const BindingFlags StaticPrivate=BindingFlags.Static|BindingFlags.NonPublic;
        const BindingFlags InstanceAll=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static int checks;
        static readonly List<string> completed=new List<string>();
        static void Check(bool value,string message){checks++;if(!value)throw new InvalidOperationException(message);}
        static void Near(double actual,double expected,string message)=>Check(Math.Abs(actual-expected)<1e-9,message+": "+actual+" != "+expected);
        static void ResetAccumulator()
        {
            var field=typeof(WorkTelemetry).GetField("aggregateFrames",StaticPrivate);
            var frames=(Array)field.GetValue(null);
            if(frames!=null)foreach(var row in frames)row.GetType().GetMethod("Reset",InstanceAll).Invoke(row,new object[]{-1,0});
            typeof(WorkTelemetry).GetField("aggregateCursor",StaticPrivate).SetValue(null,-1);
        }
        static void Add(string name,int frame,double milliseconds)
            =>typeof(WorkTelemetry).GetMethod("AddAggregate",StaticPrivate).Invoke(null,new object[]{name,frame,frame-1,milliseconds});
        static WorkTelemetry.OperationAggregate Operation(WorkTelemetry.FrameAggregate frame,string name)
            =>frame.operations.Single(row=>row.operation==name);
        static void PublicScopeAdmission()
        {
            ResetAccumulator();WorkTelemetry.Clear();
            using(WorkTelemetry.Measure("aggregate-contract-scope",null,double.MaxValue)){}
            using(WorkTelemetry.Measure("aggregate-contract-scope",null,double.MaxValue)){}
            var frames=WorkTelemetry.CaptureAggregates();Check(frames.Length==1,"Actual public Scope Dispose admitted one current frame");
            var row=Operation(frames[0],"aggregate-contract-scope");Check(row.count==2,"Two actual subthreshold scopes accumulated");
            Check(row.sumMilliseconds>=0&&!double.IsNaN(row.sumMilliseconds)&&!double.IsInfinity(row.sumMilliseconds),"Actual elapsed sum finite nonnegative");
            Check(row.maximumMilliseconds>=0&&row.maximumMilliseconds<=row.sumMilliseconds,"Actual elapsed maximum bounded by sum");
            Check(WorkTelemetry.Capture().Length==0,"Aggregate subthreshold scopes did not create original threshold events");
            Check(frames[0].frame==Time.frameCount,"Actual scope attributed to current Unity frame");
            completed.Add("Public Scope.Dispose: subthreshold admission and original event threshold preserved");
        }
        static void ExactNumericAndDetached()
        {
            ResetAccumulator();Add("numeric",1000,4.25);Add("numeric",1000,1.75);Add("other",1000,3);
            var snapshot=WorkTelemetry.CaptureAggregates();Check(snapshot.Length==1,"Same frame merged");Check(snapshot[0].operations.Length==2,"Distinct operation names retained");
            var numeric=Operation(snapshot[0],"numeric");Check(numeric.count==2,"Exact numeric count");Near(numeric.sumMilliseconds,6,"Exact numeric sum");Near(numeric.maximumMilliseconds,4.25,"Exact numeric maximum");
            Check(snapshot[0].renderedFrame==999,"Captured source rendered frame retained");
            Add("numeric",1000,10);Add("new-name",1001,2);
            Check(snapshot.Length==1&&snapshot[0].operations.Length==2&&numeric.count==2,"Detached previous snapshot count/name arrays unchanged");
            Near(numeric.sumMilliseconds,6,"Detached previous sum unchanged");Near(numeric.maximumMilliseconds,4.25,"Detached previous maximum unchanged");
            var next=WorkTelemetry.CaptureAggregates();Check(next.Length==2,"New observed frame appended");Near(Operation(next[0],"numeric").sumMilliseconds,16,"Fresh snapshot observes later mutations");
            completed.Add("Exact count/sum/max and detached immutable capture");
        }
        static void BudgetsAndOlderDisposal()
        {
            ResetAccumulator();for(int frame=1000;frame<=1070;frame++)Add("budget",frame,1);
            var frames=WorkTelemetry.CaptureAggregates();Check(frames.Length==64,"Exactly64 observed frames retained");Check(frames[0].frame==1007&&frames[63].frame==1070,"Ring evicts oldest frames in chronological order");
            for(int index=0;index<127;index++)Add("name-"+index,1070,1);
            Add("overflow-one",1070,1);Add("overflow-two",1070,1);Add(new string('x',129),1070,1);
            var last=WorkTelemetry.CaptureAggregates().Last();Check(last.operations.Length==128,"Names capped at128 per frame");Check(last.omittedCalls==3,"Excessive/oversized names explicitly counted");
            Check(last.operations.All(row=>row.operation.Length<=128),"All retained names satisfy byte-independent char bound");
            Add("budget",1040,2);var older=WorkTelemetry.CaptureAggregates();Check(older.Length==64&&older.Last().frame==1070,"Older retained disposal does not evict/advance newer frame");
            var updated=Operation(older.Single(row=>row.frame==1040),"budget");Check(updated.count==2,"Older retained frame can complete existing work");Near(updated.sumMilliseconds,3,"Older retained frame exact sum");
            Add("too-old",999,4);var after=WorkTelemetry.CaptureAggregates();Check(after.Length==64&&after[0].frame==1007&&after.Last().frame==1070,"Evicted old scope disposal cannot push out fresh evidence");
            Check(after.All(row=>row.operations.Length<=128),"Every retained frame respects operation budget");
            completed.Add("64frame/128operation/name bounds, explicit omissions and old-scope disposal");
        }
        static void ReportLabels()
        {
            var reportType=typeof(BetaDrivingTelemetry).GetNestedType("Report",BindingFlags.NonPublic);
            Check(reportType!=null,"Actual BetaDrivingTelemetry Report exists");
            var report=Activator.CreateInstance(reportType,true);var label=(string)reportType.GetField("aggregateTimingDefinition").GetValue(report);
            Check(label.IndexOf("partial",StringComparison.OrdinalIgnoreCase)>=0,"Current frame partial status is labelled");
            Check(label.IndexOf("nested",StringComparison.OrdinalIgnoreCase)>=0&&label.IndexOf("do not add",StringComparison.OrdinalIgnoreCase)>=0,"Nested inclusive overlap explicitly labelled");
            Check(reportType.GetField("operationAggregates")!=null&&reportType.GetField("aggregateTimingEnabled")!=null,"Actual report exposes serializable aggregate fields");
            completed.Add("Actual report partial-frame and overlap labels");
        }
        static void FlagOff()
        {
            Check(!WorkTelemetry.AggregateEnabled,"No flag leaves aggregate feature disabled");WorkTelemetry.Clear();
            using(WorkTelemetry.Measure("flag-off-subthreshold",null,double.MaxValue)){}
            Check(WorkTelemetry.CaptureAggregates().Length==0,"No flag yields no aggregates");Check(WorkTelemetry.Capture().Length==0,"No flag subthreshold original events unchanged");
            var frames=typeof(WorkTelemetry).GetField("aggregateFrames",StaticPrivate).GetValue(null);Check(frames==null,"No flag allocates no accumulator arrays");
            ReportLabels();completed.Add("Separate-process flag-off behavior");
        }
        static void CandidateAdmission()
        {
            string[] required={DeveloperCandidateAdmission.Flag,"-earthUnscriptedBetaSmoke","fixture-smoke","-earthUnscriptedSharedProfile","fixture-profile","-earthUnscriptedAggregateTiming"};
            DeveloperCandidateAdmission.Validate(required,true,true,true);Check(true,"Read-only aggregate option admitted with all private candidate guards");
            void Reject(string[] args,bool beta,bool requested,bool active,string reason){bool refused=false;try{DeveloperCandidateAdmission.Validate(args,beta,requested,active);}catch(InvalidDataException){refused=true;}Check(refused,reason);}
            Reject(required.Concat(new[]{"-earthUnscriptedUnknownDriver"}).ToArray(),true,true,true,"Conflicting or unknown test drivers remain refused");
            Reject(required.Concat(new[]{DeveloperCandidateAdmission.Flag}).ToArray(),true,true,true,"Duplicate candidate admission remains refused");
            Reject(required,false,true,true,"Non-beta remains refused");Reject(required,true,false,true,"Missing private request remains refused");Reject(required,true,true,false,"Inactive private root remains refused");
            completed.Add("Candidate read-only option admission preserves private and conflicting-driver guards");
        }
        public static void Run()
        {
            string output=null;bool oldRuntime=false;
            try
            {
                var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");if(at<0||at+1>=args.Length)throw new InvalidOperationException("Missing -earthCandidateReport");output=args[at+1];
                oldRuntime=(bool)typeof(WorkTelemetry).GetField("runtimeEnabled",StaticPrivate).GetValue(null);
                // Event path ON for actual public-scope threshold checks, restored at exit.
                WorkTelemetry.SetRuntimeEnabled(true);
                bool requested=Array.IndexOf(args,"-earthUnscriptedAggregateTiming")>=0;
                if(requested){Check(WorkTelemetry.AggregateEnabled,"Explicit aggregate flag enabled");PublicScopeAdmission();ExactNumericAndDetached();BudgetsAndOlderDisposal();ReportLabels();}
                else FlagOff();CandidateAdmission();
                File.WriteAllText(output,new JObject{{"status","passed"},{"checks",checks},{"aggregateFlag",requested},{"cases",new JArray(completed)},{"scope","Isolated Editor actual diagnostic admission plus synthetic private bounded-storage fixtures. No native performance or physics claim; allocation-free hot path requires separate allocation evidence."}}.ToString());
                WorkTelemetry.SetRuntimeEnabled(oldRuntime);EditorApplication.Exit(0);
            }
            catch(Exception exception)
            {
                if(output!=null)File.WriteAllText(output,new JObject{{"status","failed"},{"checks",checks},{"cases",new JArray(completed)},{"error",exception.ToString()}}.ToString());
                WorkTelemetry.SetRuntimeEnabled(oldRuntime);Debug.LogException(exception);EditorApplication.Exit(1);
            }
        }
    }
}
