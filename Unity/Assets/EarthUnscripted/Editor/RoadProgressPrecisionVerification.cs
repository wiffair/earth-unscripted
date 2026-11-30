using System;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class RoadProgressPrecisionVerification
    {
        // Exact retained public source 46116314: all38 prepared points, no Y shift.
        static Vector3[] CapturedPoints()=>new[]
        {
            new Vector3(195.8391f,17.9701f,-67.8604f),
            new Vector3(194.6972f,18.01578f,-69.5023f),
            new Vector3(193.5552f,18.05146f,-71.1442f),
            new Vector3(192.4132f,18.07714f,-72.7861f),
            new Vector3(191.2712f,18.09282f,-74.428f),
            new Vector3(190.9537f,18.098957f,-74.8846f),
            new Vector3(190.1808f,18.1185f,-76.1042f),
            new Vector3(189.1103f,18.15418f,-77.7936f),
            new Vector3(188.0397f,18.199f,-79.4829f),
            new Vector3(186.9692f,18.2532f,-81.1723f),
            new Vector3(185.8986f,18.3051f,-82.8616f),
            new Vector3(184.8281f,18.3581f,-84.551f),
            new Vector3(183.7575f,18.4121f,-86.2403f),
            new Vector3(182.6869f,18.4665f,-87.9297f),
            new Vector3(181.6164f,18.5212f,-89.619f),
            new Vector3(180.5458f,18.576f,-91.3084f),
            new Vector3(179.4753f,18.6308f,-92.9977f),
            new Vector3(178.4047f,18.6856f,-94.6871f),
            new Vector3(177.3342f,18.740447f,-96.3764f),
            new Vector3(176.2636f,18.795659f,-98.0658f),
            new Vector3(175.1931f,18.85135f,-99.7551f),
            new Vector3(174.1225f,18.907603f,-101.4445f),
            new Vector3(173.0519f,18.964381f,-103.1338f),
            new Vector3(171.9814f,19.021508f,-104.8232f),
            new Vector3(170.9108f,19.078688f,-106.5126f),
            new Vector3(169.8403f,19.135534f,-108.2019f),
            new Vector3(168.7697f,19.191613f,-109.8913f),
            new Vector3(167.6992f,19.246473f,-111.5806f),
            new Vector3(166.6286f,19.299674f,-113.27f),
            new Vector3(165.5581f,19.362875f,-114.9593f),
            new Vector3(164.6196f,19.426501f,-116.4402f),
            new Vector3(164.4461f,19.435437f,-116.6157f),
            new Vector3(163.04f,19.502233f,-118.038f),
            new Vector3(161.6338f,19.559028f,-119.4602f),
            new Vector3(160.2277f,19.605823f,-120.8825f),
            new Vector3(158.8216f,19.642619f,-122.3047f),
            new Vector3(157.4155f,19.669414f,-123.727f),
            new Vector3(157.0257f,19.675072f,-124.1212f),
        };
        static int checks;
        static void Check(bool value,string why){if(!value)throw new Exception("ROAD PROGRESS PRECISION FAIL "+why);checks++;}
        static GeoRoad Road(Vector3[] points)=>new GeoRoad{points=points};
        static float Original(GeoRoad r,Vector3 p,out int segment,out float error)
        {
            float progress=0,best=float.MaxValue,result=0;segment=-1;
            for(int i=0;i<r.points.Length-1;i++)
            {var delta=r.points[i+1]-r.points[i];float length=delta.magnitude;float t=Mathf.Clamp01(Vector3.Dot(p-r.points[i],delta)/Mathf.Max(.001f,delta.sqrMagnitude));float e=(p-(r.points[i]+delta*t)).sqrMagnitude;if(e<best){best=e;segment=i;result=progress+length*t;}progress+=length;}
            error=best;return result;
        }
        static double Residual(Vector3 a,Vector3 b,Vector3 p,out double t)
        {
            double dx=(double)b.x-a.x,dy=(double)b.y-a.y,dz=(double)b.z-a.z;
            double px=(double)p.x-a.x,py=(double)p.y-a.y,pz=(double)p.z-a.z;
            t=Math.Max(0,Math.Min(1,(px*dx+py*dy+pz*dz)/Math.Max((double).001f,dx*dx+dy*dy+dz*dz)));
            double x=px-dx*t,y=py-dy*t,z=pz-dz*t;return x*x+y*y+z*z;
        }
        static float Arc(Vector3[] points){float sum=0;for(int i=0;i<points.Length-1;i++)sum+=(points[i+1]-points[i]).magnitude;return sum;}
        public static void Run()
        {
            checks=0;var region=new GeoRegion();var points=CapturedPoints();var road=Road(points);
            var body=new Vector3(192.316437f,18.16208f,-70.277626f);var heading=new Vector3(-.6620468f,.01532537f,-.7493059f);
            var next=body+heading*.0003f;
            float oldStart=Original(road,body,out int startSegment,out float startError);
            float oldNext=Original(road,next,out int nextSegment,out float nextError);
            float start=region.RoadProgress(road,body),end=region.RoadProgress(road,next);
            double interior=Residual(points[1],points[2],next,out double ti),vertex=Residual(points[2],points[3],next,out double tv);
            bool legacySnap=startSegment==1&&nextSegment==2&&oldNext-oldStart>.0004f;
            Debug.Log("ROAD PROGRESS PRECISION LEGACY backendCounterexample="+legacySnap+" startSegment="+startSegment+" nextSegment="+nextSegment+"; diagnostic only, backend rounding may differ");
            Check(ti>0&&ti<1&&tv==0&&interior<vertex,"exact float-input local residual favors the true segment1 interior");
            float expectedInterior=(points[1]-points[0]).magnitude+(points[2]-points[1]).magnitude*(float)ti;
            Check(end==expectedInterior,"production candidate selects exact known segment1 interior float station");
            Check(end<4.0f&&end>start,"candidate retains forward interior station");
            // This is a synthetic .3mm heading step, not a replay of the native connector.
            float physicalStep=(next-body).magnitude;
            Check(end-start<=physicalStep+.0001f,"candidate synthetic advance fits physical float-input displacement plus .1mm allowance");
            Debug.Log("ROAD PROGRESS PRECISION REPRO oldStart="+oldStart.ToString("R")+" oldNext="+oldNext.ToString("R")+" candidateStart="+start.ToString("R")+" candidateNext="+end.ToString("R")+" oldDelta="+(oldNext-oldStart).ToString("R")+" candidateDelta="+(end-start).ToString("R")+" interiorError="+interior.ToString("R")+" vertexError="+vertex.ToString("R")+" interiorT="+ti.ToString("R"));
            // Retained actual S native refusal, tick3467, step-source-budget.
            // Snapshot: /private/tmp/earth33-S-actual-stopped-connector.json.
            // Uses the exact refused production pose; does not replay support or connector motion.
            var actualRefusedPose=new Vector3(192.31752f,18.162056f,-70.2764053f);
            const float actualSourceCursorBefore=3.9304378f,actualAllowedArcStep=.06705618f;
            double actualInterior=Residual(points[1],points[2],actualRefusedPose,out double actualT);
            double actualVertex=Residual(points[2],points[3],actualRefusedPose,out double actualVertexT);
            Check(actualT>0&&actualT<1&&actualVertexT==0&&actualInterior<actualVertex,"retained actual refusal has a true segment1 interior nearer than segment2 vertex");
            // Independent expected station uses explicit retained segment endpoints and
            // double local dot/residual oracle above, with production float arc convention.
            float actualExpected=(points[1]-points[0]).magnitude+(points[2]-points[1]).magnitude*(float)actualT;
            Check(Math.Abs(actualExpected-3.997051239013672f)<=.000000477f,"actual-refusal station matches independent exact-rational input oracle within two float ULPs");
            float actualCandidate=region.RoadProgress(road,actualRefusedPose);
            Check(actualCandidate==actualExpected,"production candidate exact actual-refusal interior float station");
            float actualDelta=actualCandidate-actualSourceCursorBefore;
            Check(actualDelta>=0&&actualDelta<=actualAllowedArcStep+.0001f,"actual-refusal candidate source delta fits existing native source budget without tolerance change");
            float actualLegacy=Original(road,actualRefusedPose,out int actualLegacySegment,out float actualLegacyError);
            Debug.Log("ROAD PROGRESS PRECISION ACTUAL tick=3467 gate=step-source-budget legacyStation="+actualLegacy.ToString("R")+" legacySegment="+actualLegacySegment+" legacyBudgetRefusal="+(actualLegacy-actualSourceCursorBefore>actualAllowedArcStep+.0001f)+" candidateStation="+actualCandidate.ToString("R")+" expectedStation="+actualExpected.ToString("R")+" sourceDelta="+actualDelta.ToString("R")+" allowedArcStep="+actualAllowedArcStep.ToString("R")+" interiorError="+actualInterior.ToString("R")+" vertexError="+actualVertex.ToString("R")+"; projection/source-budget check only, no support or native-fix claim");
            // Retained recurring S native refusal, settled recurring, step-source-budget.
            // Snapshot: /private/tmp/earth33-S-recurring-cursor-budget-refusal.json.
            // Uses the exact refused production pose; does not replay support or connector motion.
            var recurringRefusedPose=new Vector3(192.316238f,18.1620865f,-70.27785f);
            const float recurringSourceCursorBefore=3.99867249f,recurringAllowedArcStep=.000299930573f;
            double recurringInterior=Residual(points[1],points[2],recurringRefusedPose,out double recurringT);
            double recurringVertex=Residual(points[2],points[3],recurringRefusedPose,out double recurringVertexT);
            Check(recurringT>0&&recurringT<1&&recurringVertexT==0&&recurringInterior<recurringVertex,"retained recurring refusal has a true segment1 interior nearer than segment2 vertex");
            // Independent expected station uses explicit retained segment endpoints and
            // double local dot/residual oracle above, with production float arc convention.
            float recurringExpected=(points[1]-points[0]).magnitude+(points[2]-points[1]).magnitude*(float)recurringT;
            Check(Math.Abs(recurringExpected-3.998967170715332f)<=.000000477f,"recurring-refusal station matches independent exact-rational input oracle within two float ULPs");
            float recurringCandidate=region.RoadProgress(road,recurringRefusedPose);
            Check(recurringCandidate==recurringExpected,"production candidate exact recurring-refusal interior float station");
            float recurringDelta=recurringCandidate-recurringSourceCursorBefore;
            Check(recurringDelta>=0&&recurringDelta<=recurringAllowedArcStep+.0001f,"recurring-refusal candidate source delta fits existing native source budget without tolerance change");
            float recurringLegacy=Original(road,recurringRefusedPose,out int recurringLegacySegment,out float recurringLegacyError);
            Debug.Log("ROAD PROGRESS PRECISION RECURRING case=settled-recurring gate=step-source-budget legacyStation="+recurringLegacy.ToString("R")+" legacySegment="+recurringLegacySegment+" legacyBudgetRefusal="+(recurringLegacy-recurringSourceCursorBefore>recurringAllowedArcStep+.0001f)+" candidateStation="+recurringCandidate.ToString("R")+" expectedStation="+recurringExpected.ToString("R")+" sourceDelta="+recurringDelta.ToString("R")+" allowedArcStep="+recurringAllowedArcStep.ToString("R")+" interiorError="+recurringInterior.ToString("R")+" vertexError="+recurringVertex.ToString("R")+"; projection/source-budget check only, no support or native-fix claim");
            foreach(var offset in new[]{Vector3.zero,new Vector3(-195.8391f,-17.9701f,67.8604f),new Vector3(1024,128,-1024)})
            {
                var translated=new Vector3[points.Length];for(int i=0;i<points.Length;i++)translated[i]=points[i]+offset;
                var query=next+offset;double e=Residual(translated[1],translated[2],query,out double t);
                double v=Residual(translated[2],translated[3],query,out double unused);
                float expected=(translated[1]-translated[0]).magnitude+(translated[2]-translated[1]).magnitude*(float)t;
                Check(e<v&&region.RoadProgress(Road(translated),query)==expected,"translation retains nearest interior with exact translated float inputs "+offset);
            }
            var line=Road(new[]{new Vector3(0,0,0),new Vector3(10,0,0)});
            Check(region.RoadProgress(line,new Vector3(3,2,0))==3,"ordinary orthogonal projection");
            Check(region.RoadProgress(line,new Vector3(-2,0,0))==0&&region.RoadProgress(line,new Vector3(12,0,0))==10,"endpoint clamps");
            Check(region.RoadProgress(Road(new[]{Vector3.zero,Vector3.zero,new Vector3(10,0,0)}),new Vector3(3,2,0))==3,"degenerate segment");
            Check(region.RoadProgress(Road(new[]{Vector3.zero,new Vector3(.01f,0,0)}),new Vector3(.005f,0,0))<.001f,"retains .001 denominator floor for very short segments");
            Check(region.RoadProgress(Road(new[]{Vector3.zero,new Vector3(10,0,0),Vector3.zero}),new Vector3(5,1,0))==5,"equal residuals retain first segment");
            Check(region.RoadProgress(Road(new Vector3[0]),Vector3.zero)==0&&region.RoadProgress(Road(new[]{Vector3.zero}),Vector3.zero)==0,"empty and singleton semantics");
            var reversed=(Vector3[])points.Clone();Array.Reverse(reversed);
            Check(Math.Abs(region.RoadProgress(Road(reversed),next)-(Arc(points)-end))<.00003f,"reversed source retains complementary float arc station");
            Debug.Log("ROAD PROGRESS PRECISION PASS "+checks+"; pure projection evidence only, no native connector attribution");
        }
    }
}
