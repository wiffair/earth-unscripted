using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    public static class VerticalTerrainPavementClearanceVerification
    {
        sealed class Fixture
        {
            public readonly List<Vector3> terrain=new List<Vector3>(),roads=new List<Vector3>();public readonly List<int> indices=new List<int>();
            public readonly List<NewbridgeWorld.PavementTriangleRef> tops=new List<NewbridgeWorld.PavementTriangleRef>();
            public void GroundQuad(float x0,float z0,float x1,float z1,Func<float,float,float> height)
            {int n=terrain.Count;terrain.Add(new Vector3(x0,height(x0,z0),z0));terrain.Add(new Vector3(x0,height(x0,z1),z1));terrain.Add(new Vector3(x1,height(x1,z1),z1));terrain.Add(new Vector3(x1,height(x1,z0),z0));indices.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});}
            public void RoadTriangle(Vector3 a,Vector3 b,Vector3 c,bool ground=true)
            {tops.Add(new NewbridgeWorld.PavementTriangleRef(roads.Count,ground));roads.Add(a);roads.Add(b);roads.Add(c);}
            public void RoadQuad(float x0,float z0,float x1,float z1,Func<float,float,float> height,bool ground=true)
            {var a=new Vector3(x0,height(x0,z0),z0);var b=new Vector3(x0,height(x0,z1),z1);var c=new Vector3(x1,height(x1,z1),z1);var d=new Vector3(x1,height(x1,z0),z0);RoadTriangle(a,b,c,ground);RoadTriangle(a,c,d,ground);}
            public NewbridgeWorld.TerrainPavementResult Solve()=>NewbridgeWorld.ConstrainTerrainPavement(terrain,indices,roads,tops);
            public List<Vector3> Combined(NewbridgeWorld.TerrainPavementResult result){var all=new List<Vector3>(terrain);all.AddRange(result.addedVertices);return all;}
        }
        static float Sample(IReadOnlyList<Vector3> vertices,IReadOnlyList<int> indices,float x,float z)
        {
            float best=float.NegativeInfinity;
            for(int i=0;i+2<indices.Count;i+=3)
            {
                var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];
                float denominator=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);if(Mathf.Abs(denominator)<.0000001f)continue;
                float u=((b.z-c.z)*(x-c.x)+(c.x-b.x)*(z-c.z))/denominator,v=((c.z-a.z)*(x-c.x)+(a.x-c.x)*(z-c.z))/denominator;
                if(u<-.00001f||v<-.00001f||u+v>1.00001f)continue;best=Mathf.Max(best,a.y*u+b.y*v+c.y*(1-u-v));
            }
            return best;
        }
        static double Area(IReadOnlyList<Vector3> vertices,IReadOnlyList<int> indices)
        {double area=0;for(int i=0;i+2<indices.Count;i+=3){var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];area+=Math.Abs((double)(b.x-a.x)*(c.z-a.z)-(double)(b.z-a.z)*(c.x-a.x))*.5;}return area;}
        public static void Batch(){try{Run();UnityEditor.EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);UnityEditor.EditorApplication.Exit(1);}}
        public static void Run()
        {
            int checks=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;}
            // Actual emitted Kessock west-landing terrain/asphalt, not merely
            // source profiles or a nearest-centreline predicate.
            var landing=new Fixture();landing.terrain.AddRange(new[]{new Vector3(-728,28.439135f,2520),new Vector3(-726,29.181807f,2522),new Vector3(-726,28.439135f,2520)});landing.indices.AddRange(new[]{0,1,2});
            landing.RoadTriangle(new Vector3(-729.0644f,28.44268f,2514.2522f),new Vector3(-728.6479f,28.609585f,2521.3276f),new Vector3(-726.76556f,28.44266f,2520.6516f),false);
            // The photographed edge coordinate lies on a millimetre-rounded
            // ribbon edge. Use a strict interior barycentric point of the SAME
            // actual triangle so the assertion never depends on edge tolerance.
            var probe=landing.roads[0]*.015f+landing.roads[1]*.197f+landing.roads[2]*.788f;float probeX=probe.x,probeZ=probe.z;
            float deck=Sample(landing.roads,new[]{0,1,2},probeX,probeZ),before=Sample(landing.terrain,landing.indices,probeX,probeZ);
            Check(!float.IsInfinity(deck)&&!float.IsInfinity(before),"Actual landing probe is strictly inside both emitted triangles");
            Check(before>deck+.20f,"Actual emitted landing reproduces grass above the fitted bridge ribbon");var repaired=landing.Solve();var vertices=landing.Combined(repaired);
            Check(Sample(vertices,repaired.indices,probeX,probeZ)<=deck-.118f,"Exact emitted asphalt footprint removes the landing intrusion");
            Check(Mathf.Abs(Sample(vertices,repaired.indices,-726,2522)-29.181807f)<.001f,"Adjacent higher approach/verge corner remains unchanged outside asphalt");
            Check(Math.Abs(Area(vertices,repaired.indices)-Area(landing.terrain,landing.indices))<.001,"Landing split covers original terrain exactly without projected holes/overlap");
            for(int i=0;i<repaired.indices.Count;i+=3)Check(Vector3.Cross(vertices[repaired.indices[i+1]]-vertices[repaired.indices[i]],vertices[repaired.indices[i+2]]-vertices[repaired.indices[i]]).y>0,"Every emitted replacement retains upward terrain winding");
            var island=new Fixture();island.GroundQuad(-6,-6,6,6,(x,z)=>2);island.RoadQuad(-5,-5,-1,5,(x,z)=>1);island.RoadQuad(1,-5,5,5,(x,z)=>1);island.RoadQuad(-1,-5,1,-1,(x,z)=>1);island.RoadQuad(-1,1,1,5,(x,z)=>1);
            var ir=island.Solve();var iv=island.Combined(ir);Check(Mathf.Abs(Sample(iv,ir.indices,0,0)-2)<.0001f,"Real central traffic island remains high where there is no asphalt polygon");Check(Mathf.Abs(Sample(iv,ir.indices,5.5f,0)-2)<.0001f,"Unpaved verge retains its original height");Check(Sample(iv,ir.indices,2,0)<=.881f,"Only the actual surrounding road footprint is recessed");Check(Math.Abs(Area(iv,ir.indices)-144)<.001,"Island and surrounding road retain complete terrain coverage");
            var lower=new Fixture();lower.GroundQuad(-2,-2,2,2,(x,z)=>1);lower.RoadQuad(-2,-2,2,2,(x,z)=>8,false);lower.RoadQuad(-2,-2,2,2,(x,z)=>0,true);var lr=lower.Solve();Check(Sample(lower.Combined(lr),lr.indices,0,0)<-.118f,"Upper bridge does not shelter stray grass obstructing an actual lower road");
            var protectedGround=new Fixture();protectedGround.GroundQuad(-2,-2,2,2,(x,z)=>7.8f);protectedGround.RoadQuad(-2,-2,2,2,(x,z)=>0,false);protectedGround.RoadQuad(-2,-2,2,2,(x,z)=>8,true);var pr=protectedGround.Solve();Check(pr.changedTriangles==0&&Mathf.Abs(Sample(protectedGround.Combined(pr),pr.indices,0,0)-7.8f)<.001f,"Lower crossing does not excavate soil supporting an actual higher ground road");
            var high=new Fixture();high.GroundQuad(-2,-2,2,2,(x,z)=>100);high.RoadQuad(-2,-2,2,2,(x,z)=>0,false);var hr=high.Solve();Check(Sample(high.Combined(hr),hr.indices,0,0)<-.118f,"High erroneous grass is not preserved by an arbitrary altitude cutoff");
            var affine=new Fixture();affine.GroundQuad(-2,-2,2,2,(x,z)=>2+.1f*x);affine.RoadQuad(-1,-1,1,1,(x,z)=>1+.2f*x+.1f*z,false);var ar=affine.Solve();var av=affine.Combined(ar);
            for(int z=-4;z<=4;z++)for(int x=-4;x<=4;x++){float px=x*.2f,pz=z*.2f;Check(Mathf.Abs(Sample(av,ar.indices,px,pz)-(1+.2f*px+.1f*pz-.12f))<.001f,"Changing asphalt plane is respected throughout its emitted triangles");}
            Check(Mathf.Abs(Sample(av,ar.indices,1.5f,0)-2.15f)<.001f,"Affine clipping never alters adjacent non-road terrain");
            var empty=new Fixture();empty.GroundQuad(-2,-2,2,2,(x,z)=>12);var er=empty.Solve();Check(er.changedTriangles==0&&er.addedVertices.Count==0,"No paved footprint leaves terrain topology untouched");
            var safe=new Fixture();safe.GroundQuad(-2,-2,2,2,(x,z)=>-.06f);safe.RoadQuad(-2,-2,2,2,(x,z)=>0,false);var sr=safe.Solve();
            Check(sr.changedTriangles==0&&sr.addedVertices.Count==0,"Already-safe soil6cm below asphalt keeps its original topology and height");
            var touching=new Fixture();touching.GroundQuad(-2,-2,2,2,(x,z)=>-.01f);touching.RoadQuad(-2,-2,2,2,(x,z)=>0,false);var tr=touching.Solve();Check(Sample(touching.Combined(tr),tr.indices,0,0)<-.118f,"Only terrain entering the top2cm safety band receives the12cm recess");
            var excavated=new Fixture();excavated.GroundQuad(-3,-3,3,3,(x,z)=>4.85f);excavated.RoadQuad(-1,-1,1,1,(x,z)=>6.1f);
            var filled=excavated.Solve();var filledVertices=excavated.Combined(filled);
            Check(Mathf.Abs(Sample(filledVertices,filled.indices,0,0)-5.9f)<.001f,"Portal-cell excavation cannot leave an actual ground road floating1.25m above soil");
            Check(Mathf.Abs(Sample(filledVertices,filled.indices,2,0)-4.85f)<.001f&&Math.Abs(Area(filledVertices,filled.indices)-36)<.001,"Support repair retains the exact unpaved footprint and projected coverage");
            var deepSpan=new Fixture();deepSpan.GroundQuad(-2,-2,2,2,(x,z)=>-5);deepSpan.RoadQuad(-1,-1,1,1,(x,z)=>2,false);var deepSpanResult=deepSpan.Solve();
            Check(deepSpanResult.changedTriangles==0&&Sample(deepSpan.Combined(deepSpanResult),deepSpanResult.indices,0,0)==-5,"A bridge never fills the open space beneath its deck");
            var twoLevels=new Fixture();twoLevels.GroundQuad(-2,-2,2,2,(x,z)=>-2);twoLevels.RoadQuad(-1,-1,1,1,(x,z)=>8,false);twoLevels.RoadQuad(-1,-1,1,1,(x,z)=>0,true);var twoResult=twoLevels.Solve();
            Check(Mathf.Abs(Sample(twoLevels.Combined(twoResult),twoResult.indices,0,0)+.2f)<.001f,"Lower ground road gains soil without closing an upper bridge clearance");
            var affineSupport=new Fixture();affineSupport.GroundQuad(-2,-2,2,2,(x,z)=>-3);affineSupport.RoadQuad(-1,-1,1,1,(x,z)=>1+.2f*x+.1f*z);var affineSupportResult=affineSupport.Solve();
            Check(Mathf.Abs(Sample(affineSupport.Combined(affineSupportResult),affineSupportResult.indices,.25f,.25f)-.875f)<.001f,"Support follows the actual sloped road plane");
            VerifyBanks(Check);
            Debug.Log("VERTICAL TERRAIN CLEARANCE PASS checks="+checks);
        }
        static bool Covers(List<Vector3> vertices,List<int> indices,float x,float y)
        {
            for(int i=0;i<indices.Count;i+=3)
            {
                var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];
                if(Mathf.Abs(a.z)>.00001f||Mathf.Abs(b.z)>.00001f||Mathf.Abs(c.z)>.00001f)continue;
                float d=(b.y-c.y)*(a.x-c.x)+(c.x-b.x)*(a.y-c.y);if(Mathf.Abs(d)<.0000001f)continue;
                float u=((b.y-c.y)*(x-c.x)+(c.x-b.x)*(y-c.y))/d,v=((c.y-a.y)*(x-c.x)+(a.x-c.x)*(y-c.y))/d;
                if(u>=-.00001f&&v>=-.00001f&&u+v<=1.00001f)return true;
            }
            return false;
        }
        static void Bank(Fixture f,float x0,float x1,float bottom,float top,bool reverse=false)
        {
            int n=f.terrain.Count;f.terrain.AddRange(new[]{new Vector3(x0,bottom,0),new Vector3(x1,bottom,0),new Vector3(x1,top,0),new Vector3(x0,top,0)});
            f.indices.AddRange(reverse?new[]{n+2,n+1,n,n+3,n+2,n}:new[]{n,n+1,n+2,n,n+2,n+3});
        }
        static double PhysicalArea(List<Vector3> vertices,List<int> indices)
        {
            double area=0;for(int i=0;i<indices.Count;i+=3)area+=Vector3.Cross(vertices[indices[i+1]]-vertices[indices[i]],vertices[indices[i+2]]-vertices[indices[i]]).magnitude*.5;
            return area;
        }
        static void VerifyBanks(Action<bool,string> Check)
        {
            foreach(bool reverse in new[]{false,true})
            {
                var f=new Fixture();Bank(f,-2,2,-2,2,reverse);f.RoadQuad(-1,-1,1,1,(x,z)=>0,false);
                var r=f.Solve();var v=f.Combined(r);
                Check(r.changedTriangles==2,"Both crossing vertical bank source triangles receive clearance");
                Check(Covers(v,r.indices,-1.5f,1.5f)&&Covers(v,r.indices,1.5f,1.5f),"Vertical outside pieces retain both high banks");
                Check(Covers(v,r.indices,0,-1)&&Covers(v,r.indices,0,-.13f),"Vertical bank below road clearance remains");
                Check(!Covers(v,r.indices,0,1)&&!Covers(v,r.indices,0,-.10f),"Inside bank no longer obstructs road clearance");
                Check(Math.Abs(PhysicalArea(v,r.indices)-11.76)<.0001,"Vertical pieces retain physical area outside and below clearance");
                for(int i=0;i<r.indices.Count;i+=3)
                {
                    var normal=Vector3.Cross(v[r.indices[i+1]]-v[r.indices[i]],v[r.indices[i+2]]-v[r.indices[i]]);
                    Check(reverse?normal.z<0:normal.z>0,"Every retained bank triangle preserves its original face winding");
                }
            }
            var outside=new Fixture();Bank(outside,3,4,-2,2);outside.RoadQuad(-1,-1,1,1,(x,z)=>0);
            var o=outside.Solve();Check(o.changedTriangles==0&&o.addedVertices.Count==0&&string.Join(",",o.indices)==string.Join(",",outside.indices),"Outside bank geometry and indices remain byte-for-byte unchanged");
            var upper=new Fixture();Bank(upper,-.5f,.5f,1.5f,1.8f);upper.RoadQuad(-1,-1,1,1,(x,z)=>0,false);upper.RoadQuad(-1,-1,1,1,(x,z)=>2,true);
            var u=upper.Solve();var uv=upper.Combined(u);
            Check(Covers(uv,u.indices,0,1.8f)&&Covers(uv,u.indices,0,1.79f),"Legitimate higher ground-road supporting bank remains protected");
            Check(!Covers(uv,u.indices,0,0),"Protected upper ground is not lowered into lower travel space");
            var partial=new Fixture();Bank(partial,-2,2,-2,2);partial.RoadQuad(-1,-1,1,1,(x,z)=>0,false);partial.RoadQuad(-.5f,-1,.5f,1,(x,z)=>2,true);
            var p=partial.Solve();var pv=partial.Combined(p);
            Check(Covers(pv,p.indices,0,1.8f)&&!Covers(pv,p.indices,.75f,1.8f),"Upper ground protects only its actual footprint on a vertical bank");
            Check(Covers(pv,p.indices,1.5f,1.8f),"Upper ground clipping retains outside bank pieces");
            var ground=new Fixture();Bank(ground,-2,2,-2,2);ground.RoadQuad(-1,-1,1,1,(x,z)=>0,true);
            var g=ground.Solve();var gv=ground.Combined(g);
            Check(Covers(gv,g.indices,0,-.16f)&&!Covers(gv,g.indices,0,1),"Ground-road support and clearance both apply to vertical banks");
            Check(Covers(gv,g.indices,-1.5f,1.5f),"Ground support leaves outside banks present");
            var slope=new Fixture();Bank(slope,-2,2,-2,2);slope.RoadQuad(-1,-1,1,1,(x,z)=>.2f*x,false);
            var sl=slope.Solve();var sv=slope.Combined(sl);
            Check(Covers(sv,sl.indices,.5f,-.03f)&&!Covers(sv,sl.indices,.5f,0),"Vertical bank clearance respects sloped road plane");
            var doubled=new Fixture();Bank(doubled,-2,2,-2,2);Bank(doubled,-2,2,-2,2,true);doubled.RoadQuad(-1,-1,1,1,(x,z)=>0,false);
            var d=doubled.Solve();Check(d.changedTriangles==4&&Math.Abs(PhysicalArea(doubled.Combined(d),d.indices)-23.52)<.0002,"Double-sided emitted bank retains equal opposite physical faces");
            var outsideFootprint=new Fixture();Bank(outsideFootprint,1,2,-2,2);
            for(int i=0;i<outsideFootprint.terrain.Count;i++){var point=outsideFootprint.terrain[i];point.z=1.5f;outsideFootprint.terrain[i]=point;}
            outsideFootprint.RoadTriangle(new Vector3(0,0,0),new Vector3(0,0,2),new Vector3(2,0,0),false);
            var of=outsideFootprint.Solve();Check(of.changedTriangles==0&&of.addedVertices.Count==0&&string.Join(",",of.indices)==string.Join(",",outsideFootprint.indices),"Bank inside road bounds but outside actual emitted footprint stays exactly unchanged");
            var orthogonal=new Fixture();Bank(orthogonal,-2,2,-2,2);
            for(int i=0;i<orthogonal.terrain.Count;i++){var point=orthogonal.terrain[i];orthogonal.terrain[i]=new Vector3(point.z,point.y,point.x);}
            orthogonal.RoadQuad(-1,-1,1,1,(x,z)=>0,false);var ort=orthogonal.Solve();var ortv=orthogonal.Combined(ort);
            Check(ort.changedTriangles==2&&Math.Abs(PhysicalArea(ortv,ort.indices)-11.76)<.0001,"Orthogonal vertical bank retains physical area too");
            for(int i=0;i<ort.indices.Count;i+=3)Check(Vector3.Cross(ortv[ort.indices[i+1]]-ortv[ort.indices[i]],ortv[ort.indices[i+2]]-ortv[ort.indices[i]]).x<0,"Orthogonal bank retains face winding");
            var verticalRoad=new Fixture();verticalRoad.GroundQuad(-1,-1,1,1,(x,z)=>1);verticalRoad.RoadTriangle(new Vector3(0,-2,-2),new Vector3(0,2,-2),new Vector3(0,2,2));
            var vr=verticalRoad.Solve();Check(vr.roadTriangles==0&&vr.changedTriangles==0,"Road footprint registration still rejects zero XZ area");
        }
    }
}
