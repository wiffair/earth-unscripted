using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    // Numeric regression only: exercises the actual QA helper and source-station contract.
    public static class JunctionProfileProbeVerification
    {
        static readonly MethodInfo Offset=typeof(Native).GetMethod("JunctionRoadProbeOffset",BindingFlags.Static|BindingFlags.NonPublic);
        static int checks;
        static void Check(bool value,string label){if(!value)throw new InvalidOperationException("JUNCTION PROFILE PROBE FAIL "+label);checks++;}
        static void Near(float value,float expected,string label)=>Check(Mathf.Abs(value-expected)<.00001f,label+" actual="+value+" expected="+expected);
        static float Probe(Native.Feature f,float station,float fraction)=>(float)Offset.Invoke(null,new object[]{f,station,fraction});
        // Materialize both operands through float-return call boundaries. Mono may
        // retain extra precision for an inline expression on the comparison RHS.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static float LegacyOffset(Native.Feature f,float fraction)=>f.width*.5f*fraction+f.roadCentreOffset;
        static int FloatBits(float value)=>BitConverter.ToInt32(BitConverter.GetBytes(value),0);
        static void ExactLegacy(Native.Feature f,float fraction)
        {
            float actual=Probe(f,50,fraction),expected=LegacyOffset(f,fraction);
            int actualBits=FloatBits(actual),expectedBits=FloatBits(expected);
            Check(actualBits==expectedBits,"scalar arithmetic exactly preserved fraction="+fraction.ToString("R")+
                " actual="+actual.ToString("R")+" expected="+expected.ToString("R")+
                " actualBits="+actualBits.ToString("X8")+" expectedBits="+expectedBits.ToString("X8"));
        }
        static RoadLaneSection Section(float station,float left,float right,params float[] lanes)=>new RoadLaneSection{station=station,pavedLeft=left,pavedRight=right,laneEdges=lanes};
        static Native.Feature Feature(params RoadLaneSection[] sections)=>new Native.Feature{sourceId="numeric-fixture",width=12.8f,roadCentreOffset=0,points=new[]{new Vector3(0,0,0),new Vector3(0,10,100)},sourceStations=new[]{1000f,1100f},laneSections=sections};
        static void Triplet(Native.Feature f,float station,float left,float centre,float right,string label)
        {
            Near(Probe(f,station,-.7f),left,label+" left");Near(Probe(f,station,0),centre,label+" centre");Near(Probe(f,station,.7f),right,label+" right");
            var section=LaneProfile.AtLocal(f,station);
            foreach(float fraction in new[]{-.7f,0,.7f})
            {
                float probe=Probe(f,station,fraction);
                Check(probe>=section.PavedLeft&&probe<=section.PavedRight,label+" within authored pavement");
                var point=Vector3.Lerp(f.points[0],f.points[1],station/100);
                Near(probe,LaneProfile.WidthAt(f,point)*.5f*fraction+LaneProfile.CentreAt(f,point),label+" authoritative point query agrees");
            }
        }
        public static void Run()
        {
            checks=0;Check(Offset!=null,"actual QA helper available");
            // Both retained Bristol source IDs have this exact authored band.
            foreach(string id in new[]{"24038201","24038202"})
            {
                var f=Feature(Section(1000,-6.4f,3.4f,-3.4f,0,3.4f),Section(1100,-6.4f,3.4f,-3.4f,0,3.4f));f.sourceId=id;
                Triplet(f,1,-4.93f,-1.5f,1.93f,"Bristol "+id);
                Check(f.width*.5f*.7f+f.roadCentreOffset>LaneProfile.AtLocal(f,1).PavedRight,"legacy +4.48 is outside authored pavement");
                Near(Probe(f,1,.7f),1.93f,"corrected +0.7 is interior");
            }
            var mirrored=Feature(Section(1000,-3.4f,6.4f,-3.4f,0,3.4f));Triplet(mirrored,50,-1.93f,1.5f,4.93f,"reversed lateral profile");
            var taper=Feature(Section(1000,-3,3,-3,0,3),Section(1100,-6,3,-6,0,3));
            Triplet(taper,50,-3.375f,-.75f,1.875f,"transition midpoint");
            taper.sourceStations=new[]{1100f,1000f};Triplet(taper,25,-4.0125f,-1.125f,1.7625f,"reversed source station phase");
            var tip=Feature(Section(1000,-3,3,-3,-3,0,3),Section(1100,-6,3,-6,-3,0,3));Triplet(tip,0,-2.1f,0,2.1f,"zero-width added lane tip");
            tip.laneSections=new[]{Section(1000,2,2,2,2)};Triplet(tip,0,2,2,2,"zero-width paved tip");
            var legacy=Feature();legacy.roadCentreOffset=-1.25f;
            foreach(float fraction in new[]{-.7f,0,.7f})ExactLegacy(legacy,fraction);
            legacy.laneSections=null;Near(Probe(legacy,50,.7f),3.23f,"null profile legacy");
            Debug.Log("JUNCTION PROFILE PROBE PASS checks="+checks);
        }
    }
}
