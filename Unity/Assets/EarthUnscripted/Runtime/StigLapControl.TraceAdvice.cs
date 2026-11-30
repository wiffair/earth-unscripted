using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class StigLapControl
    {
        // Reference object deliberately excluded from strict schema-1 reflection fields.
        readonly JObject advisoryState=new JObject{["schemaVersion"]=1,["enabled"]=false,["history"]=new JArray(),["rejected"]=new JArray()};
        void RestoreTraceAdvice(JToken token)
        {
            JObject state;
            if(token==null)state=new JObject{["schemaVersion"]=1,["enabled"]=false,["history"]=new JArray(),["rejected"]=new JArray()};
            else
            {
                state=token as JObject;
                if(state==null||(int?)state["schemaVersion"]!=1||state["enabled"]?.Type!=JTokenType.Boolean||!(state["history"] is JArray)||!(state["rejected"] is JArray)||((JArray)state["history"]).Count>512||((JArray)state["rejected"]).Count>4096||state.ToString().Length>1000000)throw new ArgumentException("Invalid optional trace advice state");
                foreach(var key in (JArray)state["rejected"])if(key.Type!=JTokenType.String||((string)key).Length>512)throw new ArgumentException("Invalid advice rejection key");
                if(state["queued"]!=null&&!(state["queued"] is JObject))throw new ArgumentException("Invalid queued advice");
                if(state["active"]!=null&&!(state["active"] is JObject))throw new ArgumentException("Invalid active advice");
            }
            var copy=(JObject)state.DeepClone();advisoryState.RemoveAll();foreach(var p in copy.Properties())advisoryState[p.Name]=p.Value;
        }
        JObject AdviceChoice(string choice,string reason,JObject candidate=null)
        {
            var item=new JObject{["event"]="traceAdviceChoice",["lapIndex"]=lap,["choice"]=choice,["reason"]=reason,["setupIdentity"]=setupIdentity,["context"]=gripState.Context};
            if(candidate!=null)item["candidate"]=candidate.DeepClone();
            var history=(JArray)advisoryState["history"];history.Add(item.DeepClone());while(history.Count>512)history.RemoveAt(0);
            decisions.Add(item.DeepClone());return item;
        }
        static bool AdviceNumber(JToken token,out float number)
        {number=0;if(token==null||(token.Type!=JTokenType.Float&&token.Type!=JTokenType.Integer))return false;number=(float)token;return !float.IsNaN(number)&&!float.IsInfinity(number)&&Math.Abs(number)<1e7f;}
        string AdviceContext(JObject c)=> (string)c["context"];
        string AdviceKey(int id,JObject parameters,string context,string identity)
        {return identity+"|"+context+"|"+id+"|"+((float)parameters["entryWidthFraction"]).ToString("F5",CultureInfo.InvariantCulture)+"|"+((float)parameters["apexProgress"]).ToString("F5",CultureInfo.InvariantCulture)+"|"+((float)parameters["insideWidthFraction"]).ToString("F5",CultureInfo.InvariantCulture)+"|"+((float)parameters["exitWidthFraction"]).ToString("F5",CultureInfo.InvariantCulture);}
        bool KnownRejected(string key){foreach(var v in (JArray)advisoryState["rejected"])if((string)v==key)return true;return false;}
        void RememberRejected(string key)
        {if(!KnownRejected(key)){var list=(JArray)advisoryState["rejected"];if(list.Count<4096)list.Add(key);}}
        // This is a rule-based proposal reader, not language learning. Observations cannot
        // assign inputs, empirical grip, speed factors, physics or reference geometry.
        public JObject ConsiderTraceBrief(JObject brief)
        {
            advisoryState["enabled"]=true;
            var choices=new JArray();
            if(brief==null||brief["schemaVersion"]?.Type!=JTokenType.Integer||(double)brief["schemaVersion"]!=1||!(brief["candidates"] is JArray)||((JArray)brief["candidates"]).Count>64)
            {choices.Add(AdviceChoice("reject","unsupported or invalid trace brief"));return new JObject{["choices"]=choices,["optional"]=true};}
            foreach(var token in (JArray)brief["candidates"])
            {
                var c=token as JObject;float start,end,loss,current,reference,actual;
                // Capture trial grip evidence before any observe/confounding deferral.
                var activeTrial=advisoryState["active"] as JObject;float trialEstimate;
                if(c!=null&&activeTrial!=null&&c["cornerId"]?.Type==JTokenType.Integer&&(double)c["cornerId"]==(double)activeTrial["cornerId"]&&AdviceNumber(c["currentEstimatedGrip"],out trialEstimate)&&trialEstimate>0)
                    activeTrial["trialMeanEstimatedGrip"]=trialEstimate;
                if(c!=null&&(string)c["action"]=="observe"){choices.Add(AdviceChoice("defer","observation retained for diagnosis; no geometry experiment requested",c));continue;}
                if(c!=null&&c["action"]!=null&&(string)c["action"]!="considerGeometry"){choices.Add(AdviceChoice("reject","unsupported advice action",c));continue;}
                if(c==null||c.ToString().Length>8192||c["cornerId"]?.Type!=JTokenType.Integer||(double)c["cornerId"]<0||(double)c["cornerId"]>100000||!AdviceNumber(c["sourceStartMetres"],out start)||!AdviceNumber(c["sourceEndMetres"],out end)||!AdviceNumber(c["lossSeconds"],out loss)||!AdviceNumber(c["currentEstimatedGrip"],out current)||!AdviceNumber(c["referenceEstimatedGrip"],out reference)||!AdviceNumber(c["actualGrip"],out actual)||end<=start||loss<=0||current<=0||reference<=0||actual<=0||c["context"]?.Type!=JTokenType.String||c["referenceSetupIdentity"]?.Type!=JTokenType.String||c["currentSetupIdentity"]?.Type!=JTokenType.String)
                {choices.Add(AdviceChoice("reject","invalid observation fields"));continue;}
                int id=(int)c["cornerId"];Corner corner=corners.Find(x=>x.Id==id);
                if(corner==null||end<corner.Start*step||start>corner.End*step)
                {choices.Add(AdviceChoice("reject","unsupported corner or source range",c));continue;}
                if((string)c["currentSetupIdentity"]!=setupIdentity||(string)c["referenceSetupIdentity"]!=setupIdentity||AdviceContext(c)!=gripState.Context||Mathf.Abs(actual-liveGripCeiling)>Mathf.Max(.03f,liveGripCeiling*.10f))
                {choices.Add(AdviceChoice("defer","setup, surface/weather context or actual grip differs",c));continue;}
                if(Mathf.Abs(reference-current)>reference*.10f)
                {choices.Add(AdviceChoice("defer","estimated grip differs by over 10%; local time loss is confounded, geometry experiment deferred",c));continue;}
                if(advisoryState["queued"]!=null)
                {choices.Add(AdviceChoice("defer","one observation already queued; controller will choose after physical lap",c));continue;}
                advisoryState["queued"]=c.DeepClone();choices.Add(AdviceChoice("defer","observation queued for bounded geometry consideration after lap; no command changed",c));
            }
            return new JObject{["choices"]=choices,["optional"]=true,["geometryCandidatesPerLapMaximum"]=1};
        }
        bool AdviceTrialComparable(Corner c,bool comparable)
        {
            var active=advisoryState["active"] as JObject;
            if(!comparable||setupChangedDuringLap)return false;
            if(active==null||(int?)active["cornerId"]!=c.Id)return true; // legacy pending trial retains its original comparison path
            float baseline,trial;
            return (string)active["context"]==gripState.Context&&AdviceNumber(active["baselineMeanEstimatedGrip"],out baseline)&&baseline>0&&AdviceNumber(active["trialMeanEstimatedGrip"],out trial)&&trial>0&&Mathf.Abs(trial-baseline)<=baseline*.10f;
        }
        void ObserveAdviceTrial(Corner c,JObject tested,bool unsafeLine,bool slower,bool comparable,bool evaluated)
        {
            if(!evaluated)return;
            var active=advisoryState["active"] as JObject;
            string context=active!=null&&(int?)active["cornerId"]==c.Id?(string)active["context"]:gripState.Context;
            if(unsafeLine||(comparable&&slower))RememberRejected(AdviceKey(c.Id,tested,context,c.PreviousIdentity));
            AdviceChoice(unsafeLine?"reject":!comparable?"defer":slower?"reject":"accept",unsafeLine?"physical trial failed safety check; restored prior tested geometry":!comparable?"trial comparison unavailable after estimated grip/context/setup change; prior tested geometry retained":slower?"physical trial failed corner time check; restored prior tested geometry":"physical trial passed existing stability and corner time checks",new JObject{["cornerId"]=c.Id,["testedParameters"]=tested});
            if(active!=null&&(int?)active["cornerId"]==c.Id)advisoryState.Remove("active");
        }
        JArray BestTestedCorners()
        {
            var result=CornerProof();for(int i=0;i<corners.Count;i++){var c=corners[i];if(c.TrialPending)result[i]["parameters"]=new JObject{["entryWidthFraction"]=c.PreviousEntry,["apexProgress"]=c.PreviousApex,["insideWidthFraction"]=c.PreviousInside,["exitWidthFraction"]=c.PreviousExit};}return result;
        }
        void ApplyTraceAdvice(bool valid,bool hadPendingTrial)
        {
            var c=advisoryState["queued"] as JObject;if(c==null)return;advisoryState.Remove("queued");
            if(!valid||hadPendingTrial||setupChangedDuringLap)
            {AdviceChoice("defer",!valid?"invalid physical lap":hadPendingTrial?"existing trial evaluated first; adopted geometry gets a full lap before another proposal":"setup changed during lap",c);return;}
            var corner=corners.Find(x=>x.Id==(int)c["cornerId"]);
            if(corner==null||(string)c["currentSetupIdentity"]!=setupIdentity||AdviceContext(c)!=gripState.Context||!AdviceNumber(c["actualGrip"],out var actual)||Mathf.Abs(actual-liveGripCeiling)>Mathf.Max(.03f,liveGripCeiling*.10f))
            {AdviceChoice("defer","observation no longer matches current context",c);return;}
            float mean=corner.Samples>0?corner.Error/corner.Samples:0,util=corner.Samples>0?corner.Utilization/corner.Samples:0;
            if(corner.Samples<8||corner.Slip>.13f||mean>1.1f||corner.Risk>corner.Samples*.15f||util>.98f)
            {AdviceChoice("reject","insufficient or unstable physical evidence; retain tested geometry",c);return;}
            // Pick one small geometry knob; hints are proposals, never commands.
            var proposed=Parameters(corner);string knob;
            if((string)c["hypothesis"]=="exit_weave"&&(string)c["suggestedExperiment"]=="smaller_exit_offset"&&corner.Exit>.48f)
            {proposed["exitWidthFraction"]=Mathf.Max(.48f,corner.Exit-.02f);knob="smaller exit offset";}
            else if(corner.EntrySamples>0&&corner.EntryError/corner.EntrySamples>.6f&&corner.Entry<.94f)
            {proposed["entryWidthFraction"]=Mathf.Min(.94f,corner.Entry+.008f);knob="slightly wider entry";}
            else
            {proposed["apexProgress"]=corner.Apex<.71f?Mathf.Min(.71f,corner.Apex+.004f):corner.Apex;knob="slightly later apex";}
            string key=AdviceKey(corner.Id,proposed,gripState.Context,setupIdentity);
            // Import historical failed tuples without changing old checkpoint fields.
            foreach(var d in decisions){string reason=(string)d["reason"]??"";if((reason.Contains("unstable")||reason.Contains("regressed"))&&reason.Contains("reverted")&&d["before"] is JObject&&(int?)d["cornerId"]==corner.Id&&(string)d["setupIdentity"]==setupIdentity&&d["context"]?.Type==JTokenType.String&&(string)d["context"]==gripState.Context)RememberRejected(AdviceKey(corner.Id,(JObject)d["before"],gripState.Context,setupIdentity));}
            if(KnownRejected(key)||(float)proposed["entryWidthFraction"]==corner.Entry&&(float)proposed["apexProgress"]==corner.Apex&&(float)proposed["insideWidthFraction"]==corner.Inside&&(float)proposed["exitWidthFraction"]==corner.Exit)
            {AdviceChoice("reject","known failed or unchanged proposal; tested geometry retained",c);return;}
            corner.PreviousEntry=corner.Entry;corner.PreviousApex=corner.Apex;corner.PreviousInside=corner.Inside;corner.PreviousExit=corner.Exit;
            corner.Entry=(float)proposed["entryWidthFraction"];corner.Apex=(float)proposed["apexProgress"];corner.Inside=(float)proposed["insideWidthFraction"];corner.Exit=(float)proposed["exitWidthFraction"];corner.TrialPending=true;
            advisoryState["active"]=new JObject{["cornerId"]=corner.Id,["context"]=gripState.Context,["key"]=key,["parameters"]=proposed,["baselineMeanEstimatedGrip"]=c["currentEstimatedGrip"].DeepClone()};
            var proposal=(JObject)c.DeepClone();proposal["proposedParameters"]=proposed;AdviceChoice("try","controller chose one bounded geometry knob ("+knob+"); normal safety, grip adaptation and next-lap evaluation remain active",proposal);
        }
        void PrepareInitialTraceAdvice(bool pending)
        {
            var tested=CornerProof();var oldLine=(Vector3[])line.Clone();var oldOffset=(float[])offset.Clone();var oldArc=(float[])arc.Clone();var oldCurve=(float[])curvature.Clone();
            float oldLength=length,oldMax=maxOffset;double oldPlanned=PlannedLapLength;
            ApplyTraceAdvice(true,pending);if(advisoryState["active"]==null)return;
            try{RebuildLine();}
            catch(Exception)
            {
                line=oldLine;offset=oldOffset;arc=oldArc;curvature=oldCurve;length=oldLength;maxOffset=oldMax;PlannedLapLength=oldPlanned;
                for(int i=0;i<corners.Count;i++){var p=tested[i]["parameters"];var c=corners[i];c.Entry=(float)p["entryWidthFraction"];c.Apex=(float)p["apexProgress"];c.Inside=(float)p["insideWidthFraction"];c.Exit=(float)p["exitWidthFraction"];c.TrialPending=false;}
                RejectUnadmittedAdvice();
            }
        }
        void RejectUnadmittedAdvice()
        {var active=advisoryState["active"] as JObject;if(active==null)return;RememberRejected((string)active["key"]);AdviceChoice("reject","proposed geometry failed pavement/order admission; previous admitted line retained",active);advisoryState.Remove("active");}
    }
}
