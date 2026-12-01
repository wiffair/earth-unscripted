using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Private circuit QA driver. Reads the unmodified vehicle; writes pedals/steering only.
    // There is no physical gearbox/RPM model in the stock Brook.
    public sealed partial class StigLapControl : ISilverstoneComparisonControl
    {
        RoutePath route; Vector3[] centre,right,line; float[] offset,curvature,limits,factor;
        int[] clean,risk; float step,length; bool learning; int lap;
        float[] bounds,arc; int completedLearningLaps,setupGeneration; string setupIdentity; bool setupChangedDuringLap;
        float learnedGrip=1,gripConfidence,gripMargin=.92f,envelopeGrip=1,envelopeAge,liveGripCeiling=1,capabilityMass=1350,setupSampleAge,lastTyreFactor=1,pendingTyreScale=1;
        bool pendingCapabilityChange;
        readonly ContinuousGripState gripState=new ContinuousGripState(); int setupChanges,gripLossResponses,envelopeRebuilds;
        readonly List<Corner> corners=new List<Corner>(); readonly JArray decisions=new JArray();
        sealed class Corner
        {
            public int Id,Start,End,Sign; public bool TrialPending; public float Entry=.82f,Apex=.64f,Inside=.58f,Exit=.65f;
            public float Seconds,Error,EntryError,ExitError,Utilization,Slip,Grip,PreviousSeconds;
            public int Samples,EntrySamples,ExitSamples,Risk; public float PreviousEntry,PreviousApex,PreviousInside,PreviousExit,PreviousGrip; public string PreviousIdentity;
            public void Reset(){Seconds=Error=EntryError=ExitError=Utilization=Slip=Grip=0;Samples=EntrySamples=ExitSamples=Risk=0;}
        }
        static string Number(float v)=>v.ToString("R",CultureInfo.InvariantCulture);
        static string SetupIdentity(GameSession s)
        {
            var c=s.Car;var o=s.Profile.garage.Active;
            // Durable setup only: damage, current Grip, weather, temperature and wear
            // intentionally excluded. TyreFactor is the fitted tyre upgrade factor.
            string value="Brook-line-v2|"+c.Metrics.Model+"|"+o.engine+"|"+o.gearing+"|"+o.tyres+"|"+o.brakes+"|"+o.suspension+"|"+o.differential+
                "|"+Number(c.PowerFactor)+"|"+Number(c.SpeedLimit)+"|"+Number(c.TyreFactor)+"|"+Number(c.BrakeFactor)+"|"+Number(c.SpringFactor)+"|"+Number(c.DamperFactor)+"|"+Number(c.DifferentialFactor)+"|"+Number(c.Body.mass)+"|"+Number(c.Metrics.Track)+"|"+Number(c.Metrics.Wheelbase);
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","").ToLowerInvariant();
        }
        JObject Parameters(Corner c)=>new JObject{["entryWidthFraction"]=c.Entry,["apexProgress"]=c.Apex,["insideWidthFraction"]=c.Inside,["exitWidthFraction"]=c.Exit};
        JArray CornerProof(){var a=new JArray();foreach(var c in corners)a.Add(new JObject{["id"]=c.Id,["sourceStartMetres"]=c.Start*step,["sourceEndMetres"]=c.End*step,["turnSign"]=c.Sign,["parameters"]=Parameters(c)});return a;}
        float brakeEfficiency=.90f,peakBrake,peakLateral,peakUtilization;
        Vector3 previousVelocity; bool haveVelocity; int samples,tractionLifts; float throttle;
        float maxOffset,maximumSlip,maximumSideslip;
        public double PlannedLapLength {get;private set;}
        public JObject ExportLineProof(){var points=new JArray();foreach(var p in line)points.Add(new JArray(p.x,p.y,p.z));return new JObject{["lengthMetres"]=PlannedLapLength,["sourceCentreLineLengthMetres"]=route.Length,["setupIdentity"]=setupIdentity,["setupGeneration"]=setupGeneration,["completedLearningLaps"]=completedLearningLaps,["corners"]=CornerProof(),["learningDecisions"]=decisions.DeepClone(),["samples"]=points,["membership"]="Every sample admitted by production circuit pavement and existing width bounds; closed source-ordered candidate line. Full80checkpoints/pose/contact/distance guards still required."};}
        const int CheckpointSchema = 1;
        const System.Reflection.BindingFlags CheckpointFields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
        // Only fixed, known field types can cross the checkpoint boundary. No CLR type
        // names or executable serializer metadata are accepted from the file.
        static bool StoredField(System.Reflection.FieldInfo f)
        {
            Type t=f.FieldType;
            return !f.IsInitOnly && !f.Name.StartsWith("<",StringComparison.Ordinal) &&
                (t==typeof(float)||t==typeof(int)||t==typeof(bool)||t==typeof(string)||t==typeof(Vector3)||t==typeof(float[])||t==typeof(int[])||t==typeof(Vector3[]));
        }
        static JToken StoreValue(object value)
        {
            if(value==null)return JValue.CreateNull();
            if(value is Vector3){var v=(Vector3)value;return new JArray(v.x,v.y,v.z);}
            if(value is Array){var a=new JArray();foreach(object v in (Array)value)a.Add(StoreValue(v));return a;}
            return new JValue(value);
        }
        static JObject StoreFields(object value)
        {
            var o=new JObject();foreach(var f in value.GetType().GetFields(CheckpointFields))if(StoredField(f))o[f.Name]=StoreValue(f.GetValue(value));return o;
        }
        static float ReadFloat(JToken t)
        {
            if(t==null||(t.Type!=JTokenType.Float&&t.Type!=JTokenType.Integer))throw new ArgumentException("Invalid checkpoint number");
            float v=(float)t;if(float.IsNaN(v)||float.IsInfinity(v)||Math.Abs(v)>1e8f)throw new ArgumentException("Non-finite/out-of-range checkpoint number");return v;
        }
        static object ReadValue(JToken t,Type type,int count)
        {
            if(t==null)throw new ArgumentException("Missing checkpoint value");
            if(type==typeof(float))return ReadFloat(t);
            if(type==typeof(int)){if(t.Type!=JTokenType.Integer)throw new ArgumentException("Invalid checkpoint integer");return (int)t;}
            if(type==typeof(bool)){if(t.Type!=JTokenType.Boolean)throw new ArgumentException("Invalid checkpoint boolean");return (bool)t;}
            if(type==typeof(string)){if(t.Type==JTokenType.Null)return null;if(t.Type!=JTokenType.String||((string)t).Length>256)throw new ArgumentException("Invalid checkpoint string");return (string)t;}
            var a=t as JArray;if(a==null)throw new ArgumentException("Invalid checkpoint array");
            if(type==typeof(Vector3)){if(a.Count!=3)throw new ArgumentException("Invalid checkpoint vector");return new Vector3(ReadFloat(a[0]),ReadFloat(a[1]),ReadFloat(a[2]));}
            if(!type.IsArray||a.Count!=count)throw new ArgumentException("Checkpoint sample count differs from route");
            Type element=type.GetElementType();var result=Array.CreateInstance(element,count);
            for(int i=0;i<count;i++)result.SetValue(ReadValue(a[i],element,count),i);return result;
        }
        static void LoadFields(object value,JObject saved,int count)
        {
            if(saved==null)throw new ArgumentException("Missing checkpoint state");int expected=0;
            foreach(var f in value.GetType().GetFields(CheckpointFields))if(StoredField(f))
            {expected++;f.SetValue(value,ReadValue(saved[f.Name],f.FieldType,f.Name=="arc"?count+1:count));}
            if(saved.Count!=expected)throw new ArgumentException("Unknown checkpoint fields/schema mismatch");
        }
        static string HashText(string value)
        {using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","").ToLowerInvariant();}
        static string GeometryFingerprint(RoutePath r)
        {
            if(r==null||r.Length<=0||float.IsNaN(r.Length)||float.IsInfinity(r.Length))throw new ArgumentException("Invalid checkpoint route");
            int n=Mathf.CeilToInt(r.Length/4);if(n<3||n>100000)throw new ArgumentException("Unsupported checkpoint route size");
            var b=new StringBuilder("Stig-route-v1|");b.Append(Number(r.Length));
            for(int i=0;i<n;i++){float d=i*r.Length/n;var p=r.At(d);var f=r.PlanarForward(d);b.Append('|').Append(Number(p.x)).Append(',').Append(Number(p.y)).Append(',').Append(Number(p.z)).Append(',').Append(Number(r.Width(d))).Append(',').Append(Number(f.x)).Append(',').Append(Number(f.y)).Append(',').Append(Number(f.z));}
            return HashText(b.ToString());
        }
        // Single-backed JValues and parsed Double-backed JValues have different JSON
        // spellings. Promote Single to its exact Double value before the first write,
        // and sort object keys, so disk parsing cannot change the signed content.
        // This conversion is lossless for every float bit pattern admitted by validation.
        static JToken CanonicalCheckpointToken(JToken token)
        {
            if(token is JObject)
            {
                var source=(JObject)token;var names=new List<string>();
                foreach(var p in source.Properties())names.Add(p.Name);names.Sort(StringComparer.Ordinal);
                var result=new JObject();foreach(string name in names)result[name]=CanonicalCheckpointToken(source[name]);return result;
            }
            if(token is JArray){var result=new JArray();foreach(var v in (JArray)token)result.Add(CanonicalCheckpointToken(v));return result;}
            if(token.Type==JTokenType.Float)return new JValue(Convert.ToDouble(((JValue)token).Value,CultureInfo.InvariantCulture));
            return token.DeepClone();
        }
        static string CheckpointDigest(JObject checkpoint)
        {var copy=(JObject)CanonicalCheckpointToken(checkpoint);copy.Remove("sha256");return HashText(copy.ToString(Newtonsoft.Json.Formatting.None));}
        public JObject ExportCheckpoint()
        {
            if(route==null||line==null)throw new InvalidOperationException("BeginLap or restore before saving Stig memory");
            var savedCorners=new JArray();foreach(var c in corners)savedCorners.Add(StoreFields(c));
            var result=new JObject{["schemaVersion"]=CheckpointSchema,["kind"]="StigLapControl/full",["routeFingerprint"]=GeometryFingerprint(route),
                ["completedLearningLaps"]=completedLearningLaps,["state"]=StoreFields(this),["plannedLapLength"]=PlannedLapLength,["corners"]=savedCorners,["gripState"]=gripState.ExportCheckpoint(),["decisions"]=decisions.DeepClone()};
            result["traceAdvice"]=advisoryState.DeepClone();
            result=(JObject)CanonicalCheckpointToken(result);
            result["sha256"]=CheckpointDigest(result);return result;
        }
        // Restores controller state only. Vehicle/world pose and elapsed lap timers belong
        // to the caller. Call BeginLap to start a fresh physical lap after a process restart.
        public void RestoreCheckpoint(GameSession session,RoutePath restoredRoute,JObject checkpoint)
        {
            if(session==null||session.Car.Metrics.Model!=0)throw new ArgumentException("Checkpoint requires Brook session");
            if(checkpoint==null||(int?)checkpoint["schemaVersion"]!=CheckpointSchema||(string)checkpoint["kind"]!="StigLapControl/full")throw new ArgumentException("Unsupported Stig checkpoint schema");
            if((string)checkpoint["routeFingerprint"]!=GeometryFingerprint(restoredRoute))throw new ArgumentException("Stig checkpoint belongs to different route geometry");
            if((string)checkpoint["sha256"]!=CheckpointDigest(checkpoint))throw new ArgumentException("Stig checkpoint checksum failed");
            var candidate=new StigLapControl();candidate.route=restoredRoute;candidate.BuildLine(session);int n=candidate.line.Length;
            LoadFields(candidate,checkpoint["state"] as JObject,n);
            double planned=(double?)checkpoint["plannedLapLength"]??double.NaN;
            if(double.IsNaN(planned)||double.IsInfinity(planned)||planned<restoredRoute.Length*.95||planned>restoredRoute.Length*1.05)throw new ArgumentException("Invalid checkpoint planned length");
            candidate.PlannedLapLength=planned;
            var savedCorners=checkpoint["corners"] as JArray;
            if(savedCorners==null||savedCorners.Count!=candidate.corners.Count)throw new ArgumentException("Invalid checkpoint corner count");
            for(int i=0;i<savedCorners.Count;i++)
            {
                var detected=candidate.corners[i];var c=new Corner();LoadFields(c,savedCorners[i] as JObject,n);
                if(c.Id!=detected.Id||c.Start!=detected.Start||c.End!=detected.End||c.Sign!=detected.Sign||c.Entry<.0f||c.Entry>1||c.Apex<.3f||c.Apex>.9f||c.Inside<0||c.Inside>1||c.Exit<0||c.Exit>1||c.Samples<0||c.EntrySamples<0||c.ExitSamples<0||c.Risk<0)throw new ArgumentException("Invalid checkpoint corner geometry/state");
                candidate.corners[i]=c;
            }
            candidate.gripState.RestoreCheckpoint(checkpoint["gripState"] as JObject);
            var log=checkpoint["decisions"] as JArray;if(log==null||log.Count>100000)throw new ArgumentException("Invalid checkpoint learning decisions");
            foreach(var d in log)candidate.decisions.Add(d.DeepClone());
            candidate.RestoreTraceAdvice(checkpoint["traceAdvice"]);
            candidate.ValidateCheckpointState(restoredRoute);
            if((int?)checkpoint["completedLearningLaps"]!=candidate.completedLearningLaps)throw new ArgumentException("Checkpoint lap count differs from state");
            string identity=SetupIdentity(session);
            if(candidate.setupIdentity!=identity)
            {
                candidate.pendingTyreScale*=session.Car.TyreFactor/Mathf.Max(.01f,candidate.lastTyreFactor);candidate.lastTyreFactor=session.Car.TyreFactor;
                candidate.capabilityMass=session.Car.Body.mass;candidate.liveGripCeiling=Mathf.Max(.01f,session.Car.Grip);candidate.ObserveSetupChange(identity);candidate.BuildEnvelope(session);
            }
            // Commit only after complete validation; existing state survives rejection.
            foreach(var f in GetType().GetFields(CheckpointFields))if(StoredField(f))f.SetValue(this,f.GetValue(candidate));
            route=restoredRoute;PlannedLapLength=candidate.PlannedLapLength;
            corners.Clear();corners.AddRange(candidate.corners);decisions.Clear();foreach(var d in candidate.decisions)decisions.Add(d.DeepClone());
            gripState.RestoreCheckpoint(candidate.gripState.ExportCheckpoint());
            RestoreTraceAdvice(candidate.advisoryState);
        }
        void ValidateCheckpointState(RoutePath r)
        {
            int n=line.Length;
            if(step<=0||Mathf.Abs(step-r.Length/n)>.001f||length<=0||Mathf.Abs(length-(float)PlannedLapLength)>.01f||Mathf.Abs(arc[n]-length)>.01f||arc[0]!=0||brakeEfficiency<.75f||brakeEfficiency>.99f||learnedGrip<.01f||learnedGrip>3||gripConfidence<0||gripConfidence>1||capabilityMass<=0||pendingTyreScale<=0||lastTyreFactor<=0||setupGeneration<0||completedLearningLaps<0)throw new ArgumentException("Invalid checkpoint learner bounds");
            for(int i=0;i<n;i++)
            {
                var source=r.At(i*step);var direction=Vector3.Cross(Vector3.up,r.PlanarForward(i*step)).normalized;
                if(Vector3.Distance(source,centre[i])>.001f||Vector3.Distance(direction,right[i])>.001f||bounds[i]<0||bounds[i]>r.Width(i*step)*.5f||factor[i]<.65f||factor[i]>.995f||clean[i]<0||risk[i]<0||limits[i]<0||arc[i+1]<=arc[i]||!RuntimeQaSilverstoneComparison.CircuitPavement(r,line[i],out _)||Vector3.ProjectOnPlane(line[i]-centre[i],Vector3.up).magnitude>bounds[i]+.01f||Vector3.Dot(line[(i+1)%n]-line[i],centre[(i+1)%n]-centre[i])<=0)throw new ArgumentException("Invalid checkpoint map sample "+i);
            }
        }
        public void ImportLegacySeed(GameSession session,RoutePath restoredRoute,JObject proof,JObject result)
        {
            if(proof==null||result==null||(bool?)result["validStigHotlap"]!=true||Mathf.Abs(((float?)proof["sourceCentreLineLengthMetres"]??0)-restoredRoute.Length)>.01f)throw new ArgumentException("Legacy seed requires valid matching hotlap evidence");
            var candidate=new StigLapControl();candidate.BeginLap(session,restoredRoute,true,0);
            var exported=proof["corners"] as JArray;if(exported==null||exported.Count!=candidate.corners.Count)throw new ArgumentException("Legacy seed corner count differs");
            for(int i=0;i<exported.Count;i++)
            {
                var c=candidate.corners[i];var old=exported[i];
                if((int?)old["id"]!=c.Id||(int?)old["turnSign"]!=c.Sign||Mathf.Abs(ReadFloat(old["sourceStartMetres"])-c.Start*candidate.step)>.01f||Mathf.Abs(ReadFloat(old["sourceEndMetres"])-c.End*candidate.step)>.01f)throw new ArgumentException("Legacy seed corner geometry differs");
                var p=old["parameters"];c.Entry=ReadFloat(p?["entryWidthFraction"]);c.Apex=ReadFloat(p?["apexProgress"]);c.Inside=ReadFloat(p?["insideWidthFraction"]);c.Exit=ReadFloat(p?["exitWidthFraction"]);
                if(c.Entry<0||c.Entry>1||c.Apex<.3f||c.Apex>.9f||c.Inside<0||c.Inside>1||c.Exit<0||c.Exit>1)throw new ArgumentException("Invalid legacy corner parameters");
            }
            candidate.RebuildLine();var points=proof["samples"] as JArray;
            if(points==null||points.Count!=candidate.line.Length)throw new ArgumentException("Legacy seed sample count differs");
            for(int i=0;i<points.Count;i++)if(Vector3.Distance((Vector3)ReadValue(points[i],typeof(Vector3),3),candidate.line[i])>.02f)throw new ArgumentException("Legacy seed line geometry differs");
            JObject hotlap=null,terminalCondition=null;var laps=result["laps"] as JArray;if(laps!=null)foreach(var l in laps)if((string)l["phase"]=="stig_hotlap"&&(bool?)l["valid"]==true){hotlap=l["stigController"] as JObject;terminalCondition=l["endCondition"] as JObject;}
            if(hotlap==null)throw new ArgumentException("Legacy seed has no valid Stig hotlap");
            candidate.learnedGrip=ReadFloat(hotlap["learnedGrip"]);candidate.gripConfidence=ReadFloat(hotlap["gripConfidence"]);candidate.brakeEfficiency=ReadFloat(hotlap["brakeEfficiency"]);
            candidate.gripMargin=.92f+.06f*candidate.gripConfidence;
            // Legacy BH reports lack the complete context key. The valid paved lap's
            // terminal condition is authoritative; a fresh car has not contacted road yet.
            if(terminalCondition==null||(int?)terminalCondition["weather"]!=0)throw new ArgumentException("Legacy seed lacks unambiguous terminal surface condition");
            float wetness=ReadFloat(terminalCondition["surfaceWetness"]);
            if(wetness<0||wetness>1)throw new ArgumentException("Invalid legacy terminal wetness");
            string condition=wetness>.15f?"wet":wetness>.03f?"damp":"dry";
            candidate.gripState.SeedLegacy(candidate.learnedGrip,candidate.gripConfidence,"paved/"+condition);
            candidate.completedLearningLaps=(int?)proof["completedLearningLaps"]??0;
            var oldDecisions=proof["learningDecisions"] as JArray;if(oldDecisions!=null)foreach(var d in oldDecisions)candidate.decisions.Add(d.DeepClone());
            candidate.decisions.Add(new JObject{["event"]="legacyPartialSeedImported",["completeCheckpoint"]=false,["sourceSetupIdentity"]=proof["setupIdentity"]?.DeepClone(),["preserved"]="tested exported corner geometry, learned grip, confidence, brake efficiency",["missing"]="per-sample factor map, grip context history, pending trial and previous corner metrics; initialized explicitly"});
            candidate.BuildEnvelope(session);RestoreCheckpoint(session,restoredRoute,candidate.ExportCheckpoint());
        }

        public static float RemainingAcceleration(float total,float lateral)
            =>Mathf.Sqrt(Mathf.Max(0,total*total-lateral*lateral));
        public static float StockDriveForce(float speed,float speedLimit,float power)
            =>8600*power*Mathf.Clamp01(1-Mathf.Abs(speed)/Mathf.Max(1,speedLimit));
        public void BeginLap(GameSession s,RoutePath r,bool learn,int index)
        {
            if(s.Car.Metrics.Model!=0)throw new InvalidOperationException("Stig controller supports the Brook wheel-force model only");
            capabilityMass=s.Car.Body.mass;liveGripCeiling=Mathf.Max(.01f,s.Car.Grip);
            learning=learn;lap=index;haveVelocity=false;peakBrake=peakLateral=peakUtilization=0;samples=tractionLifts=0;maximumSlip=maximumSideslip=0;
            string identity=SetupIdentity(s);
            if(route!=r)
            {
                route=r;setupIdentity=identity;setupGeneration++;completedLearningLaps=0;brakeEfficiency=.90f;learnedGrip=Mathf.Max(.01f,s.Car.Grip);liveGripCeiling=learnedGrip;lastTyreFactor=s.Car.TyreFactor;capabilityMass=s.Car.Body.mass;BuildLine(s);
                decisions.Add(new JObject{["event"]="newTrackMemory",["setupIdentity"]=identity,["generation"]=setupGeneration});
            }
            else if(setupIdentity!=identity){pendingTyreScale*=s.Car.TyreFactor/Mathf.Max(.01f,lastTyreFactor);lastTyreFactor=s.Car.TyreFactor;ObserveSetupChange(identity);}
            setupChangedDuringLap=false;
            if(learn&&(bool)advisoryState["enabled"]&&advisoryState["queued"]!=null){bool pending=false;foreach(var c in corners)if(c.TrialPending)pending=true;PrepareInitialTraceAdvice(pending);}
            foreach(var corner in corners)corner.Reset();
            BuildEnvelope(s);
        }
        void ObserveSetupChange(string identity)
        {
            string previous=setupIdentity;setupIdentity=identity;setupGeneration++;setupChanges++;setupChangedDuringLap=true;pendingCapabilityChange=true;
            decisions.Add(new JObject{["event"]="setupCapabilityAdaptation",["previousIdentity"]=previous,["setupIdentity"]=identity,["generation"]=setupGeneration,["trackMemoryRetained"]=true});
        }
        static int Wrap(int i,int count)=>(i%count+count)%count;
        int Index(float station)
        {
            float d=Mathf.Repeat(station,length);int lo=0,hi=line.Length;
            while(lo+1<hi){int mid=(lo+hi)/2;if(arc[mid]<=d)lo=mid;else hi=mid;}return lo;
        }
        Vector3 Point(float station)
        {
            float d=Mathf.Repeat(station,length);int i=Index(d);
            return Vector3.Lerp(line[i],line[(i+1)%line.Length],(d-arc[i])/Mathf.Max(.001f,arc[i+1]-arc[i]));
        }
        float LineStation(Vector3 p)
        {
            float best=float.PositiveInfinity,at=0;
            for(int j=0;j<line.Length;j++)
            {
                Vector3 a=line[j],v=line[(j+1)%line.Length]-a;v.y=0;Vector3 d=p-a;d.y=0;
                float t=v.sqrMagnitude>1e-8f?Mathf.Clamp01(Vector3.Dot(d,v)/v.sqrMagnitude):0;
                float error=(d-v*t).sqrMagnitude;
                if(error<best){best=error;at=Mathf.Lerp(arc[j],arc[j+1],t);}
            }
            return Mathf.Repeat(at,length);
        }
        Vector3 Forward(float station){var f=Point(station+2)-Point(station-2);f.y=0;return f.normalized;}
        float Curve(float station)=>curvature[Index(station)];
        void BuildLine(GameSession s)
        {
            length=route.Length;int n=Mathf.CeilToInt(length/4);step=length/n;
            centre=new Vector3[n];right=new Vector3[n];line=new Vector3[n];offset=new float[n];curvature=new float[n];limits=new float[n];factor=new float[n];clean=new int[n];risk=new int[n];
            float halfCar=s.Car.Metrics.Track*.5f+.45f;bounds=new float[n];
            for(int i=0;i<n;i++){float d=i*step;centre[i]=route.At(d);right[i]=Vector3.Cross(Vector3.up,route.PlanarForward(d)).normalized;line[i]=centre[i];factor[i]=.88f;bounds[i]=Mathf.Max(0,route.Width(d)*.5f-halfCar-.25f);}
            DetectCorners();RebuildLine();
        }
        void DetectCorners()
        {
            corners.Clear();int n=centre.Length;var turn=new float[n];
            for(int i=0;i<n;i++)
            {
                Vector3 a=centre[i]-centre[Wrap(i-3,n)],b=centre[(i+3)%n]-centre[i];a.y=b.y=0;
                turn[i]=Vector3.SignedAngle(a,b,Vector3.up)*Mathf.Deg2Rad/(3*step);
            }
            // Start at a straight/sign boundary so a corner spanning start/finish is one corner.
            int origin=0;for(int i=0;i<n;i++)if(Mathf.Abs(turn[i])<.0015f){origin=i;break;}
            int j=0;while(j<n)
            {
                int at=Wrap(origin+j,n);if(Mathf.Abs(turn[at])<.0015f){j++;continue;}
                int sign=turn[at]>0?1:-1,start=j;float angle=0;
                while(j<n&&turn[Wrap(origin+j,n)]*sign>=.0015f){angle+=Mathf.Abs(turn[Wrap(origin+j,n)])*step;j++;}
                if(angle<.12f||(j-start)*step<20)continue;
                // Extensions are deliberately long enough to open entry before turning in.
                corners.Add(new Corner{Id=corners.Count,Start=origin+start-Mathf.CeilToInt(60/step),End=origin+j+Mathf.CeilToInt(45/step),Sign=sign});
            }
        }
        static float Smooth(float x){x=Mathf.Clamp01(x);return x*x*x*(x*(x*6-15)+10);}
        float CornerProgress(Corner c,int i)=>Mathf.Repeat(i-c.Start,centre.Length)/(c.End-c.Start);
        float Shape(Corner c,float q)
        {
            float a=.26f,b=c.Apex,d=.91f;
            if(q<a)return Mathf.Lerp(0,-c.Entry,Smooth(q/a));
            if(q<b)return Mathf.Lerp(-c.Entry,c.Inside,Smooth((q-a)/(b-a)));
            if(q<d)return Mathf.Lerp(c.Inside,-c.Exit,Smooth((q-b)/(d-b)));
            return Mathf.Lerp(-c.Exit,0,Smooth((q-d)/(1-d)));
        }
        void RebuildLine()
        {
            int n=centre.Length;maxOffset=0;
            for(int i=0;i<n;i++)
            {
                float sum=0,weight=0;
                foreach(var c in corners){float q=CornerProgress(c,i);if(q>1)continue;float w=Mathf.Sin(q*Mathf.PI);sum+=c.Sign*Shape(c,q)*w;weight+=w;}
                offset[i]=Mathf.Clamp(sum/Mathf.Max(1,weight),-1,1)*bounds[i];line[i]=centre[i]+right[i]*offset[i];
            }
            // Low-pass offsets, rather than shortest-path/Laplacian positions: preserve
            // explicit outside/late-apex/outside anchors while rounding transitions.
            for(int pass=0;pass<4;pass++)
            {
                var filtered=(float[])offset.Clone();for(int i=0;i<n;i++)filtered[i]=Mathf.Clamp((offset[Wrap(i-1,n)]+2*offset[i]+offset[(i+1)%n])*.25f,-bounds[i],bounds[i]);offset=filtered;
            }
            for(int i=0;i<n;i++)line[i]=centre[i]+right[i]*offset[i];
            var unsmoothed=(Vector3[])line.Clone();
            for(int i=0;i<n;i++)
            {
                var smooth=(unsmoothed[Wrap(i-1,n)]+2*unsmoothed[i]+unsmoothed[(i+1)%n])*.25f;
                var displacement=Vector3.ProjectOnPlane(smooth-centre[i],Vector3.up);
                displacement=Vector3.ClampMagnitude(displacement,bounds[i]);
                for(int tries=0;tries<12;tries++)
                {
                    var p=centre[i]+displacement;
                    if(RuntimeQaSilverstoneComparison.CircuitPavement(route,p,out float y)){p.y=y;line[i]=p;break;}
                    displacement*=.5f;line[i]=centre[i];
                }
                offset[i]=Vector3.Dot(line[i]-centre[i],right[i]);
            }
            AdmitAndMeasureLine();
        }
        // Shared unchanged production admission/arc/curvature tail.
        void AdmitAndMeasureLine()
        {
            int n=centre.Length;
            PlannedLapLength=0;arc=new float[n+1];
            for(int i=0;i<n;i++)
            {
                if(!RuntimeQaSilverstoneComparison.CircuitPavement(route,line[i],out _))throw new InvalidOperationException("Racing line left admitted pavement");
                maxOffset=Mathf.Max(maxOffset,Vector3.ProjectOnPlane(line[i]-centre[i],Vector3.up).magnitude);
                var travel=Vector3.ProjectOnPlane(line[(i+1)%n]-line[i],Vector3.up);var sourceTravel=Vector3.ProjectOnPlane(centre[(i+1)%n]-centre[i],Vector3.up);
                if(Vector3.Dot(travel,sourceTravel)<=0)throw new InvalidOperationException("Racing line reversed source ordering");
                PlannedLapLength+=Vector3.Distance(line[i],line[(i+1)%n]);arc[i+1]=(float)PlannedLapLength;
            }
            if(PlannedLapLength<route.Length*.95||PlannedLapLength>route.Length*1.05)throw new InvalidOperationException("Racing line length outside bounded complete route");
            length=(float)PlannedLapLength;
            for(int i=0;i<n;i++)
            {
                Vector3 a=line[i]-line[Wrap(i-1,n)],b=line[(i+1)%n]-line[i];a.y=b.y=0;
                float denominator=a.magnitude*b.magnitude*(a+b).magnitude;
                curvature[i]=denominator>.01f?2*Vector3.Cross(a,b).y/denominator:0;
            }
        }
        float Available(GameSession s,float speed)
            =>1.05f*Mathf.Max(.01f,Mathf.Min(learnedGrip*gripMargin,liveGripCeiling))*(9.81f+1.1f*speed*speed/capabilityMass);
        void BuildEnvelope(GameSession s)
        {
            int n=line.Length;envelopeGrip=Mathf.Max(.01f,Mathf.Min(learnedGrip*gripMargin,liveGripCeiling));envelopeAge=0;envelopeRebuilds++;
            float mu=1.05f*envelopeGrip,mass=capabilityMass;
            float top=s.Car.SpeedLimit;
            for(int i=0;i<n;i++)
            {
                float k=0;for(int j=-2;j<=2;j++)k=Mathf.Max(k,Mathf.Abs(curvature[Wrap(i+j,n)]));
                float allowance=mu*factor[i],denominator=k-allowance*1.1f/mass;
                limits[i]=denominator>.00001f?Mathf.Min(top,Mathf.Sqrt(allowance*9.81f/denominator)):top;
            }
            // Cyclic braking + power-feasible acceleration passes. No assumed instant
            // jump to the next corner's speed, and no change to vehicle forces/grip.
            for(int pass=0;pass<5;pass++)
            {
                for(int i=n-1;i>=0;i--)
                {
                    int next=(i+1)%n;float following=limits[next];
                    if(limits[i]<=following)continue;
                    float ds=Vector3.Distance(line[i],line[next]);
                    float slope=Vector3.Dot(Physics.gravity,(line[next]-line[i]).normalized);
                    float k=Mathf.Max(Mathf.Abs(curvature[i]),Mathf.Abs(curvature[next]));
                    float lo=following,hi=limits[i];
                    // Solve combined braking at the incoming speed, not the slower
                    // following sample. This retains the lateral demand while braking.
                    for(int solve=0;solve<20;solve++)
                    {
                        float candidate=(lo+hi)*.5f;
                        float decel=brakeEfficiency*RemainingAcceleration(Available(s,candidate)*.98f,candidate*candidate*k)+.43f*candidate*candidate/mass+.025f*candidate-slope;
                        if(candidate*candidate<=following*following+2*decel*ds)lo=candidate;else hi=candidate;
                    }
                    limits[i]=Mathf.Min(limits[i],lo);
                }
                for(int i=0;i<n;i++)
                {
                    int next=(i+1)%n;float v=limits[i],drive=StockDriveForce(v,s.Car.SpeedLimit,s.Car.PowerFactor);
                    float slope=Vector3.Dot(Physics.gravity,(line[next]-line[i]).normalized);
                    float acceleration=Mathf.Max(0,(drive-.43f*v*v)/mass-.025f*v+slope);
                    limits[next]=Mathf.Min(limits[next],Mathf.Sqrt(v*v+2*acceleration*Vector3.Distance(line[i],line[next])));
                }
            }
        }
        public SilverstoneComparisonCommand Step(GameSession s,RoutePath ignored,float station,float dt)
        {
            float sourceStation=station;station=LineStation(s.Car.Body.position);
            capabilityMass=s.Car.Body.mass;liveGripCeiling=Mathf.Max(.01f,s.Car.Grip);
            bool setupChange=false;setupSampleAge+=Mathf.Max(0,dt);
            if(setupSampleAge>=.1f)
            {
                setupSampleAge=0;string identity=SetupIdentity(s);setupChange=identity!=setupIdentity;
                if(setupChange){pendingTyreScale*=s.Car.TyreFactor/Mathf.Max(.01f,lastTyreFactor);lastTyreFactor=s.Car.TyreFactor;ObserveSetupChange(identity);}
            }
            float priorGrip=liveGripCeiling;
            envelopeAge+=Mathf.Max(0,dt);
            // Capability changes rebuild limits, never erase the learned track map.
            // Grip loss has an immediate command cap below, even between rebuilds.
            float effectivePrior=Mathf.Max(.01f,Mathf.Min(learnedGrip*gripMargin,liveGripCeiling));
            if(setupChange||(envelopeAge>=.25f&&effectivePrior<envelopeGrip*.95f)||(envelopeAge>=.75f&&Mathf.Abs(effectivePrior-envelopeGrip)>envelopeGrip*.01f)||(envelopeAge>=3&&Mathf.Abs(effectivePrior-envelopeGrip)>.002f))BuildEnvelope(s);
            var c=s.Car;float speed=c.AbsoluteSpeed;int i=Index(station);Vector3 f=Forward(station),rr=Vector3.Cross(Vector3.up,f);
            Vector3 bodyForward=Vector3.ProjectOnPlane(c.transform.forward,Vector3.up).normalized;
            float heading=Vector3.SignedAngle(bodyForward,f,Vector3.up)*Mathf.Deg2Rad;
            float lateralError=Vector3.Dot(c.Body.position-Point(station),rr);
            Vector3 velocity=Vector3.ProjectOnPlane(c.Body.linearVelocity,Vector3.up);
            float beta=speed>3?Mathf.Atan2(Vector3.Dot(velocity,c.transform.right),Vector3.Dot(velocity,bodyForward)):0;
            float rear=Mathf.Max(Mathf.Abs(c.WheelSlip[0]),Mathf.Abs(c.WheelSlip[2]));
            float measuredLateral=0,measuredLongitudinal=0;
            if(haveVelocity&&dt>0)
            {
                var acceleration=(c.Body.linearVelocity-previousVelocity)/dt-Physics.gravity;
                measuredLateral=Mathf.Abs(Vector3.Dot(acceleration,rr));measuredLongitudinal=Vector3.Dot(acceleration,f);
            }
            previousVelocity=c.Body.linearVelocity;haveVelocity=true;samples++;
            peakLateral=Mathf.Max(peakLateral,measuredLateral);maximumSlip=Mathf.Max(maximumSlip,rear);maximumSideslip=Mathf.Max(maximumSideslip,Mathf.Abs(beta));
            float k=Curve(station),total=Available(s,speed),aLat=Mathf.Max(speed*speed*Mathf.Abs(k),measuredLateral*.85f);
            float utilization=aLat/Mathf.Max(.01f,total);peakUtilization=Mathf.Max(peakUtilization,utilization);
            float yawResidual=Mathf.Abs(c.Body.angularVelocity.y-speed*k);
            bool stable=Mathf.Abs(beta)<.09f&&Mathf.Abs(lateralError)<1.1f&&Mathf.Abs(heading)<.12f&&rear<.10f&&yawResidual<.45f;
            int grounded=0;for(int wheel=0;wheel<4;wheel++)if(c.WheelGrounded[wheel])grounded++;
            string surface=c.RoadSurface?"paved":"loose";
            string condition=c.SurfaceIce>.05f?"ice":c.SurfaceSnow>.1f?"snow":c.SurfaceFrost>.1f?"frost":c.SurfaceWetness>.15f?"wet":c.SurfaceWetness>.03f?"damp":"dry";
            // Rear drive can demonstrate only roughly half the whole-car friction
            // budget longitudinally. Braking uses all four tyres.
            float axleScale=s.Input.Throttle>.05f&&s.Input.Brake<.05f?2:1;
            float observedLong=measuredLongitudinal*axleScale;
            float requestedLong=(s.Input.Throttle*StockDriveForce(speed,c.SpeedLimit,c.PowerFactor)-s.Input.Brake*34000*c.BrakeFactor)/capabilityMass*axleScale;
            int priorSetupEvents=gripState.SetupChanges;
            gripState.Update(new ContinuousGripState.Sample{Dt=dt,ModelGripPrior=priorGrip,GroundedWheels=grounded,SurfaceContext=surface+"/"+condition,
                LateralAcceleration=measuredLateral,LongitudinalAcceleration=observedLong,LateralDemand=speed*speed*Mathf.Abs(k),LongitudinalDemand=requestedLong,
                RearSyntheticSlip=rear,SideslipRadians=beta,TrackingStable=stable,CapabilityChanged=pendingCapabilityChange,SetupGripScale=pendingTyreScale});
            if(pendingCapabilityChange&&gripState.SetupChanges>priorSetupEvents){pendingCapabilityChange=false;pendingTyreScale=1;}
            if(grounded>=2&&gripState.Context!=null){learnedGrip=(float)gripState.EffectiveGrip;gripConfidence=(float)gripState.Confidence;gripMargin=.92f+.06f*gripConfidence;}
            gripLossResponses=gripState.LossResponses;
            // A changed prior clamps all commands immediately; empirical memories
            // and track/corner parameters survive weather, surface and setup changes.
            total=Available(s,speed);aLat=Mathf.Max(speed*speed*Mathf.Abs(k),measuredLateral*.85f);utilization=aLat/Mathf.Max(.01f,total);peakUtilization=Mathf.Max(peakUtilization,utilization);
            if(learning)
            {
                if(stable&&speed>limits[i]*.90f){clean[i]++;}
                else if(speed>8&&(Mathf.Abs(beta)>.13f||Mathf.Abs(lateralError)>1.6f||rear>.18f)){risk[i]++;}
                foreach(var corner in corners)
                {
                    float q=CornerProgress(corner,i);if(q>1)continue;
                    corner.Seconds+=Mathf.Max(0,dt);corner.Samples++;corner.Error+=Mathf.Abs(lateralError);corner.Utilization+=utilization;corner.Grip+=c.Grip;
                    corner.Slip=Mathf.Max(corner.Slip,Mathf.Max(rear,Mathf.Abs(beta)));if(!stable&&speed>8)corner.Risk++;
                    if(q<.45f){corner.EntryError+=Mathf.Abs(lateralError);corner.EntrySamples++;}
                    if(q>.72f){corner.ExitError+=Mathf.Abs(lateralError);corner.ExitSamples++;}
                }
                if(s.Input.Brake>.25f&&Mathf.Abs(k)<.005f&&measuredLongitudinal<0)peakBrake=Mathf.Max(peakBrake,-measuredLongitudinal);
            }
            int followingIndex=(i+1)%line.Length;float fraction=(Mathf.Repeat(station,length)-arc[i])/Mathf.Max(.001f,arc[i+1]-arc[i]);
            float plannedTarget=Mathf.Sqrt(Mathf.Lerp(limits[i]*limits[i],limits[followingIndex]*limits[followingIndex],fraction));
            float target=plannedTarget*Mathf.Sqrt(Mathf.Min(1,Mathf.Max(.01f,learnedGrip*gripMargin)/envelopeGrip));
            bool rejoining=Mathf.Abs(lateralError)>2||Mathf.Abs(beta)>.18f;
            if(rejoining)target=Mathf.Min(target,Mathf.Max(5,speed*.86f));
            float look=Mathf.Clamp(6+speed*.32f,6,23);var local=c.transform.InverseTransformPoint(Point(station+look));
            float pp=Mathf.Atan2(2*c.Metrics.Wheelbase*local.x,Mathf.Max(1,local.x*local.x+local.z*local.z));
            float ff=Mathf.Atan(c.Metrics.Wheelbase*k);
            float steering=.8f*pp+.2f*ff-.065f*(c.Body.angularVelocity.y-speed*k)+.15f*beta;
            float steer=Mathf.Clamp(steering*Mathf.Rad2Deg/Mathf.Lerp(30,10,Mathf.Clamp01(speed/48)),-1,1);
            float remaining=RemainingAcceleration(total*.98f,aLat),mass=c.Body.mass;
            float drive=StockDriveForce(speed,c.SpeedLimit,c.PowerFactor),drag=.43f*speed*speed+mass*.025f*speed;
            int next=(i+1)%line.Length;
            float ds=Mathf.Max(.01f,Vector3.Distance(line[i],line[next]));
            float feedforward=(limits[next]*limits[next]-limits[i]*limits[i])/(2*ds);
            feedforward=rejoining?0:feedforward*speed/Mathf.Max(1,plannedTarget);
            float gravity=Vector3.Dot(Physics.gravity,(line[next]-line[i]).normalized);
            float desiredAcceleration=feedforward+(target-speed)*2.3f;
            float tyreAcceleration=desiredAcceleration-gravity+drag/mass;
            // Braking reserve uses observed lateral acceleration. An unachievable
            // future line demand must never suppress the brakes when overspeed.
            float brakingReserve=RemainingAcceleration(total*.98f,measuredLateral*.85f);
            if(speed>target+3)brakingReserve=Mathf.Max(brakingReserve,total*.75f);
            float brake=0,wanted=0;
            if(tyreAcceleration<-.25f)
                brake=Mathf.Clamp01(Mathf.Min(-tyreAcceleration,Mathf.Max(1,brakingReserve))*mass/(34000*c.BrakeFactor));
            else
            {
                float force=Mathf.Max(0,tyreAcceleration*mass);
                float rearReserve=mass*remaining*.5f;
                wanted=drive>1?Mathf.Clamp01(Mathf.Min(force,rearReserve)/drive):0;
                if(rear>.04f){wanted*=Mathf.Clamp01(1-(rear-.04f)*4);tractionLifts++;}
                if(Mathf.Abs(beta)>.14f||Mathf.Abs(heading)>.3f)wanted*=.2f;
            }
            if(brake>.001f)throttle=0;else throttle=Mathf.MoveTowards(throttle,wanted,dt*8);
            return new SilverstoneComparisonCommand{Steer=steer,Throttle=throttle,Brake=brake,Handbrake=0,TargetMps=target,
                Diagnostic=new JObject{["controller"]="Stig grip-envelope",["setupIdentity"]=setupIdentity,["trackMemoryRetained"]=true,["observedGripPrior"]=priorGrip,["learnedGrip"]=learnedGrip,["gripConfidence"]=gripConfidence,["gripSafetyMargin"]=gripMargin,["gripContext"]=gripState.Context,["gripResponse"]=gripState.LastResponse,["gripContextsRetained"]=gripState.ContextCount,["airGripSamplesExcluded"]=gripState.ExcludedAirSamples,["envelopeGrip"]=envelopeGrip,["setupChanges"]=setupChanges,["gripLossResponses"]=gripLossResponses,["envelopeRebuilds"]=envelopeRebuilds,["learning"]=learning,["lapIndex"]=lap,["targetMps"]=target,["sourceStation"]=sourceStation,["lineStation"]=station,["estimatedAvailableAcceleration"]=total,["measuredLateralAcceleration"]=measuredLateral,["estimatedLateralUtilization"]=utilization,["rearSyntheticExcess"]=rear,["sideslipRadians"]=beta,["lineErrorMetres"]=lateralError,["cornerFactor"]=factor[i],["brakeEfficiency"]=brakeEfficiency,["remainingCombinedAcceleration"]=remaining,["brakingReserve"]=brakingReserve,["envelopeFeedforwardAcceleration"]=feedforward,["gradeAcceleration"]=gravity}};
        }
        public void EndLap(JObject report)
        {
            report["stigController"]=new JObject{["learning"]=learning,["samples"]=samples,["peakMeasuredLateralAcceleration"]=peakLateral,["peakEstimatedLateralUtilization"]=peakUtilization,["peakSyntheticRearExcess"]=maximumSlip,["peakSideslipRadians"]=maximumSideslip,["tractionLifts"]=tractionLifts,["maximumLineOffsetMetres"]=maxOffset,["brakeEfficiency"]=brakeEfficiency,["scope"]="Limit-seeking normal-input controller; two laps do not prove global optimum. No physical RPM/gears/torque curve exist in stock model."};
            report["stigController"]["setupIdentity"]=setupIdentity;report["stigController"]["setupGeneration"]=setupGeneration;
            report["stigController"]["completedLearningLaps"]=completedLearningLaps;report["stigController"]["corners"]=CornerProof();
            report["stigController"]["setupChangedDuringLap"]=setupChangedDuringLap;
            report["stigController"]["trackMemoryRetained"]=true;report["stigController"]["learnedGrip"]=learnedGrip;report["stigController"]["gripConfidence"]=gripConfidence;
            report["stigController"]["setupChanges"]=setupChanges;report["stigController"]["gripLossResponses"]=gripLossResponses;report["stigController"]["envelopeRebuilds"]=envelopeRebuilds;
            if(!learning){report["stigController"]["lineGeometryFrozen"]=true;report["stigController"]["liveGripAdaptation"]=true;report["stigController"]["learningDecisions"]=decisions.DeepClone();return;}
            bool valid=(bool?)report["valid"]==true;
            bool adviceEnabled=(bool)advisoryState["enabled"];bool hadPendingTrial=false;foreach(var pending in corners)if(pending.TrialPending)hadPendingTrial=true;
            var geometryBefore=CornerProof();
            var lapDecisions=new JArray();
            foreach(var c in corners)
            {
                bool evaluatedTrial=c.TrialPending;var before=Parameters(c);string reason=adviceEnabled&&valid&&c.Samples>=8?"tested geometry retained while optional advice is considered":"invalid or insufficient physical lap; retained";
                float mean=c.Samples>0?c.Error/c.Samples:0,util=c.Samples>0?c.Utilization/c.Samples:0;
                if(valid&&c.Samples>=8)
                {
                    bool unsafeLine=c.Slip>.13f||mean>1.1f||c.Risk>c.Samples*.15f||util>.98f;
                    float meanGrip=c.Samples>0?c.Grip/c.Samples:0;
                    bool comparable=c.PreviousIdentity==setupIdentity&&c.PreviousGrip>0&&Mathf.Abs(meanGrip-c.PreviousGrip)<c.PreviousGrip*.10f;
                    bool slower=comparable&&c.PreviousSeconds>0&&c.Seconds>c.PreviousSeconds*1.025f;
                    if(c.TrialPending)
                    {
                        c.TrialPending=false;
                        if(slower||unsafeLine||(adviceEnabled&&!AdviceTrialComparable(c,comparable)))
                        {
                            c.Entry=c.PreviousEntry;c.Apex=c.PreviousApex;c.Inside=c.PreviousInside;c.Exit=c.PreviousExit;
                            reason=unsafeLine?"second physical lap trial unstable; reverted prior tested geometry":adviceEnabled&&!AdviceTrialComparable(c,comparable)?"trial estimated grip/context/setup not comparable; reverted prior tested geometry":"corner time regressed >2.5%; reverted prior tested geometry";
                        }
                        else reason=adviceEnabled?"physical lap accepted tested geometry trial; retained":"physical lap accepted tested wider-entry/late-apex trial; retained for continued adaptation";
                    }
                    else if(lap!=1&&!adviceEnabled)
                    {
                        c.TrialPending=true;
                        c.PreviousEntry=c.Entry;c.PreviousApex=c.Apex;c.PreviousInside=c.Inside;c.PreviousExit=c.Exit;
                        float entry=c.EntrySamples>0?c.EntryError/c.EntrySamples:0,exit=c.ExitSamples>0?c.ExitError/c.ExitSamples:0;
                        c.Entry=Mathf.Clamp(c.Entry+(unsafeLine&&entry>1?.025f:.04f),.72f,.94f);
                        c.Apex=Mathf.Clamp(c.Apex+(unsafeLine?.025f:.012f),.60f,.71f);
                        c.Inside=Mathf.Clamp(c.Inside+(unsafeLine?-.055f:.025f),.38f,.72f);
                        c.Exit=Mathf.Clamp(c.Exit+(exit>1?-.035f:.025f),.48f,.82f);
                        reason=unsafeLine?"tracking/slip/grip demand: wider entry, later shallower apex":"stable physical corner: bounded wider-entry/late-apex trial";
                    }
                    if(adviceEnabled)ObserveAdviceTrial(c,before,unsafeLine,slower,AdviceTrialComparable(c,comparable),evaluatedTrial);
                    c.PreviousSeconds=c.Seconds;c.PreviousIdentity=setupIdentity;c.PreviousGrip=meanGrip;
                }
                var decision=new JObject{["lapIndex"]=lap,["cornerId"]=c.Id,["setupIdentity"]=setupIdentity,["before"]=before,["after"]=Parameters(c),["reason"]=reason,["seconds"]=c.Seconds,["samples"]=c.Samples,["meanLineErrorMetres"]=mean,["meanUtilization"]=util,["peakSlipOrSideslip"]=c.Slip,["meanObservedGrip"]=c.Samples>0?c.Grip/c.Samples:0,["riskSamples"]=c.Risk};lapDecisions.Add(decision);decisions.Add(decision.DeepClone());
            }
            if(adviceEnabled)ApplyTraceAdvice(valid,hadPendingTrial);
            report["stigController"]["cornerLearning"]=lapDecisions;report["stigController"]["setupIdentity"]=setupIdentity;report["stigController"]["setupChangedDuringLap"]=setupChangedDuringLap;
            if(valid)
            {
                completedLearningLaps++;
                var oldLine=(Vector3[])line.Clone();var oldOffset=(float[])offset.Clone();var oldArc=(float[])arc.Clone();var oldCurvature=(float[])curvature.Clone();
                float oldLength=length,oldMaximumOffset=maxOffset;double oldPlannedLength=PlannedLapLength;
                try{RebuildLine();}
                catch(Exception rejected)
                {
                    line=oldLine;offset=oldOffset;arc=oldArc;curvature=oldCurvature;length=oldLength;maxOffset=oldMaximumOffset;PlannedLapLength=oldPlannedLength;
                    for(int j=0;j<corners.Count;j++)
                    {
                        var old=geometryBefore[j]["parameters"];var corner=corners[j];corner.Entry=(float)old["entryWidthFraction"];corner.Apex=(float)old["apexProgress"];corner.Inside=(float)old["insideWidthFraction"];corner.Exit=(float)old["exitWidthFraction"];corner.TrialPending=false;
                    }
                    if(adviceEnabled)RejectUnadmittedAdvice();
                    var evidence=new JObject{["event"]="geometryTrialRejectedBeforeDriving",["reason"]=rejected.Message,["previousAdmittedLineRetained"]=true};decisions.Add(evidence);report["stigController"]["geometryRejection"]=evidence.DeepClone();
                }
            }
            report["stigController"]["completedLearningLaps"]=completedLearningLaps;
            for(int i=0;i<factor.Length;i++)
            {
                if(valid&&clean[i]>=2&&risk[i]==0)factor[i]=Mathf.Min(.995f,factor[i]+(lap==0?.035f:.025f));
                if(risk[i]>0)factor[i]=Mathf.Max(.65f,factor[i]-.025f);
                clean[i]=risk[i]=0;
            }
            if(adviceEnabled){report["stigController"]["traceAdvice"]=advisoryState.DeepClone();report["stigController"]["bestTestedCorners"]=BestTestedCorners();}
            if(peakBrake>5)brakeEfficiency=Mathf.Clamp(peakBrake/10.3f,.75f,.99f);
        }
    }
}
