using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Complements the unchanged captured contact verifier and vertical-bank
    // verifier: float clipping must not grant a nonvertical source a new wall.
    public static class BristolTerrainClippingAreaVerification
    {
        static List<Vector3> Vertices(BristolTerrainContactVerification.CapturedTriangle t)
        {var v=new List<Vector3>();foreach(var p in t.vertices)v.Add(p.Value);return v;}
        static double Projected(Vector3 a,Vector3 b,Vector3 c)
            =>((double)b.x-a.x)*((double)c.z-a.z)-((double)b.z-a.z)*((double)c.x-a.x);
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        public static void Run()
        {
            var fixture=JsonUtility.FromJson<BristolTerrainContactVerification.CapturedFixture>(File.ReadAllText(Path.Combine(Application.dataPath,"EarthUnscripted/Editor/Fixtures/BristolTerrainSeamContact.json")));
            int checks=0;void Check(bool ok,string label){if(!ok)throw new Exception("Bristol clipping area: "+label);checks++;}
            foreach(bool ground in new[]{false,true})foreach(var fan in fixture.fans)foreach(int mode in new[]{0,1,2})
            {
                var terrain=Vertices(fan);var own=Vertices(fixture.roads[0]);var south=Vertices(fixture.roads[1]);
                Check(Math.Abs(Projected(terrain[0],terrain[1],terrain[2]))>1e-7,"captured source has nondegenerate XZ area");
                var roads=new List<Vector3>(mode==2?south:own);if(mode!=0)roads.AddRange(mode==2?own:south);
                var refs=new List<NewbridgeWorld.PavementTriangleRef>();for(int i=0;i<roads.Count;i+=3)refs.Add(new NewbridgeWorld.PavementTriangleRef(i,ground));
                var result=NewbridgeWorld.ConstrainTerrainPavement(terrain,new[]{0,1,2},roads,refs);var all=new List<Vector3>(terrain);all.AddRange(result.addedVertices);
                Check(!result.sideClosureAttempted&&result.sideClosureTriangles==0,"default no-inventory call grants no wall authority");
                Check(result.origins.Count==result.indices.Count/3,"one original lineage per surface triangle");
                double signed=0,absolute=0;
                for(int i=0;i<result.indices.Count;i+=3)
                {
                    var a=all[result.indices[i]];var b=all[result.indices[i+1]];var c=all[result.indices[i+2]];
                    Check(Finite(a.x)&&Finite(a.y)&&Finite(a.z)&&Finite(b.x)&&Finite(b.y)&&Finite(b.z)&&Finite(c.x)&&Finite(c.y)&&Finite(c.z),"referenced geometry is finite");
                    double twice=Projected(a,b,c);Check(Math.Abs(twice)>=1e-7,"nonvertical source creates no projection-collapsed physical sliver");signed+=twice;absolute+=Math.Abs(twice);
                }
                // Exact dyadic projected totals measured from the pre-AF helper,
                // including its existing float32 clipping residuals. These are
                // historical compatibility references, not idealized hole-free area.
                double expectedSigned=mode==0?Projected(terrain[0],terrain[1],terrain[2]):fan.triangleInSubmesh==28?-.15928363800048828125:-.45686817169189453125;
                double expectedAbsolute=mode==0?Math.Abs(expectedSigned):fan.triangleInSubmesh==28?.15935420989990234375:.45686817169189453125;
                Check(signed==expectedSigned&&absolute==expectedAbsolute,"exact historical signed and absolute projected coverage is preserved");
            }
            // A genuinely vertical original retains physical surface area
            // through the same split machinery; this guards the other branch.
            var bank=new List<Vector3>{new Vector3(-2,-2,0),new Vector3(2,-2,0),new Vector3(2,2,0),new Vector3(-2,2,0)};
            var deck=new List<Vector3>{new Vector3(-1,0,-1),new Vector3(-1,0,1),new Vector3(1,0,1),new Vector3(-1,0,-1),new Vector3(1,0,1),new Vector3(1,0,-1)};
            var vertical=NewbridgeWorld.ConstrainTerrainPavement(bank,new[]{0,1,2,0,2,3},deck,new[]{new NewbridgeWorld.PavementTriangleRef(0,false),new NewbridgeWorld.PavementTriangleRef(3,false)});
            var bankAll=new List<Vector3>(bank);bankAll.AddRange(vertical.addedVertices);double physical=0;
            for(int i=0;i<vertical.indices.Count;i+=3)
            {
                var a=bankAll[vertical.indices[i]];var b=bankAll[vertical.indices[i+1]];var c=bankAll[vertical.indices[i+2]];
                var normal=Vector3.Cross(b-a,c-a);Check(Projected(a,b,c)==0&&normal.z>0,"original vertical bank retains its orientation and physical surface");physical+=normal.magnitude*.5;
            }
            Check(vertical.changedTriangles==2&&Math.Abs(physical-11.76)<.0001,"original vertical outside/below-clearance physical area survives");
            Debug.Log("BRISTOL CLIPPING AREA PASS checks="+checks+" nonvertical original fans=28,41 ground=false,true own/both/reverse; original vertical bank retained");
        }
    }
}
