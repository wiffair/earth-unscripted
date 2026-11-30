using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class StigLapControl
    {
        // A reference-only holder deliberately does not enter the reflection checkpoint schema.
        readonly JObject instructorDemonstration = new JObject { ["enabled"] = false };
        public void EnablePrivateInstructorDemonstration() { instructorDemonstration["enabled"] = true; }

        // Explicit private fork only: call after BeginLap(...,false,...) and before Step.
        // Fork-only corner demonstration parameters; no scalar factors, physics, pose or safety changes.
        public JObject PrepareInstructorExitDemonstration(GameSession session)
        {
            if (!(bool)instructorDemonstration["enabled"]) throw new InvalidOperationException("Explicit private instructor mode required");
            if (learning || samples != 0 || route == null || line == null) throw new InvalidOperationException("Instructor preparation requires a fresh non-learning lap");
            if (session == null || session.Car.Metrics.Model != 0 || SetupIdentity(session) != setupIdentity) throw new InvalidOperationException("Instructor session/setup differs");
            if(instructorDemonstration["receipt"] is JObject prior){var reused=(JObject)prior.DeepClone();reused["reusedFrozenDemonstration"]=true;return reused;}
            var receipt = new JObject { ["kind"]="privateInstructorExitDemonstration", ["applied"]=false, ["learned"]=false,
                ["sourceCurvatureThresholdPerMetre"]=.0012f, ["beforeLengthMetres"]=PlannedLapLength,
                ["guards"]="Existing pavement, source order and route length admission; finite samples, existing width; source-normal points use admitted pavement heights. Physics, factors, grip and safety unchanged." };
            // Roll back every mutable field/array, including envelope accounting, on rejection.
            var saved = StoreFields(this); double savedLength = PlannedLapLength;
            var savedCorners = new JArray(); foreach (var c in corners) savedCorners.Add(StoreFields(c));
            var restoredTrials = new JArray(); var windows = new JArray();
            try
            {
                foreach (var c in corners) if (c.TrialPending)
                {
                    restoredTrials.Add(new JObject { ["cornerId"]=c.Id, ["pendingParameters"]=Parameters(c) });
                    c.Entry=c.PreviousEntry; c.Apex=c.PreviousApex; c.Inside=c.PreviousInside; c.Exit=c.PreviousExit; c.TrialPending=false;
                    ((JObject)restoredTrials[restoredTrials.Count-1])["testedPreviousParameters"]=Parameters(c);
                }
                if (restoredTrials.Count>0) RebuildLine();
                int initialRebuilds=envelopeRebuilds; float initialAge=envelopeAge;
                BuildEnvelope(session);float baselineObjective=InstructorModelSeconds();
                float baselinePeak=InstructorPeak(curvature,0,curvature.Length-1);
                var testedParameters=CornerProof();int candidateCount=0,admittedCount=0,acceptedCount=0;
                float bestObjective=baselineObjective;
                // Broad legal-width alternatives precede local refinement. These are
                // instructor hypotheses, never imposed on Stig or declared optimal.
                float[,] profiles={ {.94f,.52f,.90f,.86f}, {.98f,.62f,.84f,.94f},
                    {.94f,.70f,.78f,.90f}, {.98f,.60f,.94f,.78f} };
                var profileEvidence=new JArray();
                for(int profile=0;profile<profiles.GetLength(0);profile++)
                {
                    var priorParameters=CornerProof();
                    var oldLine=(Vector3[])line.Clone();var oldOffset=(float[])offset.Clone();var oldArc=(float[])arc.Clone();var oldCurve=(float[])curvature.Clone();var oldLimits=(float[])limits.Clone();
                    double oldPlanned=PlannedLapLength;float oldLength=length,oldMax=maxOffset;
                    foreach(var corner in corners)for(int axis=0;axis<4;axis++)InstructorParameter(corner,axis,profiles[profile,axis]);
                    candidateCount++;bool accepted=false;
                    var evidence=new JObject { ["profileIndex"]=profile,["entry"]=profiles[profile,0],["apex"]=profiles[profile,1],["inside"]=profiles[profile,2],["exit"]=profiles[profile,3],["accepted"]=false };
                    try
                    {
                        RebuildLine();ValidateInstructorSamples();BuildEnvelope(session);float objective=InstructorModelSeconds();admittedCount++;
                        evidence["admitted"]=true;evidence["estimatedSeconds"]=objective;
                        if(objective<bestObjective-.0001f && InstructorPeak(curvature,0,curvature.Length-1)<=baselinePeak*1.10f+.0001f)
                        {bestObjective=objective;acceptedCount++;accepted=true;evidence["accepted"]=true;}
                    }
                    catch(InvalidOperationException rejected){evidence["admitted"]=false;evidence["reason"]=rejected.Message;}
                    if(!accepted)
                    {
                        for(int j=0;j<corners.Count;j++)
                        {
                            var p=priorParameters[j]["parameters"];var c=corners[j];
                            c.Entry=(float)p["entryWidthFraction"];c.Apex=(float)p["apexProgress"];c.Inside=(float)p["insideWidthFraction"];c.Exit=(float)p["exitWidthFraction"];
                        }
                        line=oldLine;offset=oldOffset;arc=oldArc;curvature=oldCurve;limits=oldLimits;
                        PlannedLapLength=oldPlanned;length=oldLength;maxOffset=oldMax;
                    }
                    profileEvidence.Add(evidence);
                }
                // One bounded coordinate sweep. It models the whole cyclic braking and
                // acceleration envelope, so exit value depends on the following straight.
                foreach(var corner in corners)
                {
                    for(int axis=0;axis<4 && candidateCount<128;axis++)
                    {
                        float original=InstructorParameter(corner,axis);
                        float increment=axis==1?.025f:.04f;
                        float selected=original;
                        for(int direction=-1;direction<=1 && candidateCount<128;direction+=2)
                        {
                            float candidate=Mathf.Clamp(original+direction*increment,axis==0?.72f:axis==1?.50f:axis==2?.38f:.48f,axis==0?.98f:axis==1?.75f:axis==2?.94f:.94f);
                            if(Mathf.Abs(candidate-selected)<1e-6f)continue;
                            var oldLine=(Vector3[])line.Clone();var oldOffset=(float[])offset.Clone();var oldArc=(float[])arc.Clone();var oldCurve=(float[])curvature.Clone();var oldLimits=(float[])limits.Clone();
                            double oldPlanned=PlannedLapLength;float oldLength=length,oldMax=maxOffset;
                            InstructorParameter(corner,axis,candidate);candidateCount++;
                            bool accepted=false;
                            try
                            {
                                RebuildLine();ValidateInstructorSamples();BuildEnvelope(session);float objective=InstructorModelSeconds();admittedCount++;
                                if(objective<bestObjective-.0001f && InstructorPeak(curvature,0,curvature.Length-1)<=baselinePeak*1.10f+.0001f)
                                {bestObjective=objective;selected=candidate;acceptedCount++;accepted=true;}
                            }
                            catch(InvalidOperationException){ /* Keep the last admitted fork candidate. */ }
                            if(!accepted)
                            {
                                InstructorParameter(corner,axis,selected);line=oldLine;offset=oldOffset;arc=oldArc;curvature=oldCurve;limits=oldLimits;
                                PlannedLapLength=oldPlanned;length=oldLength;maxOffset=oldMax;
                            }
                        }
                    }
                }
                receipt["wholeLapSearch"]=new JObject { ["objective"]="Cyclic sum ds / mean model speed, existing grip/braking/power envelope; not measured lap time or proof of global optimum",
                    ["globalProfiles"]=profileEvidence,["candidateBudget"]=128,["candidates"]=candidateCount,["admitted"]=admittedCount,["acceptedSteps"]=acceptedCount,
                    ["baselineEstimatedSeconds"]=baselineObjective,["selectedEstimatedSeconds"]=bestObjective,
                    ["testedParameters"]=testedParameters,["demonstrationParameters"]=CornerProof() };
                int n=line.Length; var sourceCurve=new float[n]; int origin=-1;
                for(int i=0;i<n;i++)
                {
                    // Three-sample source chord test also protects real curve boundaries.
                    Vector3 a=centre[i]-centre[Wrap(i-3,n)],b=centre[Wrap(i+3,n)]-centre[i]; a.y=b.y=0;
                    sourceCurve[i]=Mathf.Abs(Vector3.SignedAngle(a,b,Vector3.up)*Mathf.Deg2Rad/(3*step));
                    if(sourceCurve[i]>.0012f) origin=i;
                }
                // Closed all-straight synthetic geometry is not an exit demonstration.
                if(origin>=0)
                {
                    int scan=1;
                    while(scan<n)
                    {
                        int at=Wrap(origin+scan,n);
                        if(sourceCurve[at]>.0012f){scan++;continue;}
                        int begin=scan; while(scan<n && sourceCurve[Wrap(origin+scan,n)]<=.0012f)scan++;
                        int finish=scan-1;
                        // Fixed boundary buffers preserve entry/apex/core and real source bends.
                        int first=begin+2,last=finish-2;
                        if((last-first)*step<24)continue;
                        // Stop at the first settled centre return, before the next entry.
                        for(int k=first+4;k<last-2;k++)
                        {
                            int i=Wrap(origin+k,n),j=Wrap(origin+k+1,n),h=Wrap(origin+k+2,n);
                            if(Mathf.Abs(offset[i])<.08f&&Mathf.Abs(offset[j])<.08f&&Mathf.Abs(offset[h])<.08f){last=k;break;}
                        }
                        if((last-first)*step<24)continue;
                        int startIndex=Wrap(origin+first,n),endIndex=Wrap(origin+last,n);
                        float startOffset=offset[startIndex],endOffset=offset[endIndex];
                        // A return to centre must end nearer centre and cannot cross it.
                        if(Mathf.Abs(endOffset)>.35f||Mathf.Abs(endOffset)>Mathf.Abs(startOffset)+.02f||(startOffset*endOffset<0&&Mathf.Abs(endOffset)>.08f))continue;
                        float lo=Mathf.Min(startOffset,endOffset),hi=Mathf.Max(startOffset,endOffset),excess=0,variation=0;
                        for(int k=first;k<=last;k++)
                        {
                            float o=offset[Wrap(origin+k,n)];excess=Mathf.Max(excess,Mathf.Max(lo-o,o-hi));
                            if(k>first)variation+=Mathf.Abs(o-offset[Wrap(origin+k-1,n)]);
                        }
                        // Only overshoot/reversal, not an already monotonic exit, qualifies.
                        if(excess<.25f&&variation-Mathf.Abs(startOffset-endOffset)<.5f)continue;
                        var oldLine=(Vector3[])line.Clone();var oldOffset=(float[])offset.Clone();
                        float beforePeak=InstructorPeak(curvature,origin+first-1,origin+last+1);
                        BuildEnvelope(session);float beforeObjective=InstructorModelSeconds();
                        for(int k=first+1;k<last;k++)
                        {
                            int i=Wrap(origin+k,n);float t=(float)(k-first)/(last-first);
                            float o=Mathf.Lerp(startOffset,endOffset,Smooth(t));
                            var p=centre[i]+right[i]*o;
                            if(!RuntimeQaSilverstoneComparison.CircuitPavement(route,p,out float y))throw new InvalidOperationException("Instructor candidate left pavement");
                            p.y=y;line[i]=p;offset[i]=o;
                        }
                        ValidateInstructorSamples(); maxOffset=0; AdmitAndMeasureLine();
                        float afterPeak=InstructorPeak(curvature,origin+first-1,origin+last+1);
                        // Do not exchange an artificial hump for a sharper boundary transition.
                        BuildEnvelope(session);float afterObjective=InstructorModelSeconds();
                        if(afterPeak>beforePeak+1e-6f || afterObjective>=beforeObjective-.0001f)
                        { line=oldLine;offset=oldOffset;maxOffset=0;AdmitAndMeasureLine();continue; }
                        windows.Add(new JObject { ["sourceStartMetres"]=startIndex*step,["sourceEndMetres"]=endIndex*step,
                            ["sampleCount"]=last-first+1,["startOffsetMetres"]=startOffset,["endOffsetMetres"]=endOffset,
                            ["removedOffsetOvershootMetres"]=excess,["beforePeakCurvaturePerMetre"]=beforePeak,["afterPeakCurvaturePerMetre"]=afterPeak,
                            ["sourcePeakCurvaturePerMetre"]=InstructorPeak(sourceCurve,origin+first,origin+last),["beforeEstimatedWholeLapSeconds"]=beforeObjective,["afterEstimatedWholeLapSeconds"]=afterObjective,["boundarySamplesFixed"]=true });
                    }
                }
                ValidateInstructorSamples();maxOffset=0;AdmitAndMeasureLine();BuildEnvelope(session);
                envelopeRebuilds=initialRebuilds;envelopeAge=initialAge;BuildEnvelope(session);
                receipt["wholeLapSearch"]["finalEstimatedSeconds"]=InstructorModelSeconds();
                receipt["applied"]=windows.Count>0||acceptedCount>0;receipt["windows"]=windows;receipt["restoredPendingTrials"]=restoredTrials;
                receipt["afterLengthMetres"]=PlannedLapLength;receipt["reason"]=(windows.Count>0||acceptedCount>0)?"Admitted bounded whole-lap model search and optional monotonic exit returns":"No candidate improved the current whole-lap model estimate";
                instructorDemonstration["receipt"]=receipt.DeepClone();return receipt;
            }
            catch(Exception rejected)
            {
                LoadFields(this,saved,line.Length);PlannedLapLength=savedLength;
                for(int i=0;i<corners.Count;i++)LoadFields(corners[i],(JObject)savedCorners[i],line.Length);
                receipt["reason"]=rejected.Message;receipt["rolledBack"]=true;receipt["afterLengthMetres"]=PlannedLapLength;
                receipt["windows"]=new JArray();receipt["restoredPendingTrials"]=new JArray();return receipt;
            }
        }
        static float InstructorParameter(Corner c,int axis) => axis==0?c.Entry:axis==1?c.Apex:axis==2?c.Inside:c.Exit;
        static void InstructorParameter(Corner c,int axis,float v)
        {if(axis==0)c.Entry=v;else if(axis==1)c.Apex=v;else if(axis==2)c.Inside=v;else c.Exit=v;}
        float InstructorModelSeconds()
        {
            double seconds=0;for(int i=0;i<line.Length;i++)
            {int next=(i+1)%line.Length;seconds+=Vector3.Distance(line[i],line[next])/Mathf.Max(.5f,(limits[i]+limits[next])*.5f);}
            if(double.IsNaN(seconds)||double.IsInfinity(seconds))throw new InvalidOperationException("Non-finite instructor objective");
            return (float)seconds;
        }
        float InstructorPeak(float[] values,int first,int last)
        {float peak=0;for(int i=first;i<=last;i++)peak=Mathf.Max(peak,Mathf.Abs(values[Wrap(i,values.Length)]));return peak;}
        void ValidateInstructorSamples()
        {
            for(int i=0;i<line.Length;i++)
            {
                var p=line[i];if(float.IsNaN(p.x)||float.IsNaN(p.y)||float.IsNaN(p.z)||float.IsInfinity(p.x)||float.IsInfinity(p.y)||float.IsInfinity(p.z)||
                    Vector3.ProjectOnPlane(p-centre[i],Vector3.up).magnitude>bounds[i]+.001f)throw new InvalidOperationException("Instructor candidate failed finite/width guard");
            }
        }
    }
}
