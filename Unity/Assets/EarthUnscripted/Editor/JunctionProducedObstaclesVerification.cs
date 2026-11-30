using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    public static class JunctionProducedObstaclesVerification
    {
        const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        static int checks;
        static void Check(bool value,string why){checks++;if(!value)throw new InvalidOperationException("Produced obstacles: "+why);}
        static Vector3 P(float x,float z,float y=0)=>new Vector3(x+128,y,z+128);
        static NewbridgeWorld.Feature Feature(string id,string category,float width,params Vector3[] points)=>new NewbridgeWorld.Feature{id=id,sourceId=id,category=category,kind=category=="road"?"residential":"footway",width=width,level="0",points=points,sourceNodeIds=points.Select((p,i)=>p.x==128&&p.z==128?"osm:mouth":"osm:"+id+i).ToArray()};
        static NewbridgeWorld.Map T()=>new NewbridgeWorld.Map{features=new[]{Feature("through","road",8,P(-40,0),P(0,0),P(40,0)),Feature("join","road",8,P(0,0),P(0,40))},minX=0,minZ=0,maxX=256,maxZ=256,nx=2,nz=2,gridStep=256,heights=new[]{-.2f,-.2f,-.2f,-.2f},buildings=Array.Empty<NewbridgeWorld.Building>()};
        static NewbridgeWorld.Feature Path()=>Feature("path","path",1,P(4.5f,4.6f,100),P(5.7f,4.6f,100));
        static PathsD Footprints(NewbridgeWorld.Map source)
        {
            var clips=(IEnumerable)typeof(NewbridgeWorld).GetMethod("GroundPathObstacles",All).Invoke(null,new object[]{source});var result=new PathsD();
            foreach(var clip in clips)result.AddRange((PathsD)clip.GetType().GetField("footprint",All).GetValue(clip));return Clipper.Union(result,new PathsD(),FillRule.NonZero,3);
        }
        static double Overlap(IEnumerable<NewbridgeWorld.PavingPatch> paving,PathsD obstacle)=>paving.Where(p=>!p.island).Sum(p=>Math.Abs(Clipper.Area(Clipper.Intersect(new PathsD{p.outline},obstacle,FillRule.NonZero,3))));
        static double Area(IEnumerable<NewbridgeWorld.PavingPatch> paving)=>paving.Where(p=>!p.island).Sum(p=>Math.Abs(Clipper.Area(p.outline)));
        static void Add(NewbridgeWorld.Map map,NewbridgeWorld.Feature path)=>map.features=map.features.Concat(new[]{path}).ToArray();
        static Vector3[] BatchTriangles(object batch)
        {
            var type=batch.GetType();var property=type.GetProperty("Vertices",All);
            var vertices=((IEnumerable<Vector3>)(property==null?type.GetField("Vertices",All).GetValue(batch):property.GetValue(batch))).ToArray();
            var indices=((IEnumerable<int>)type.GetProperty("Indices",All).GetValue(batch)).ToArray();
            if(indices.Length%3!=0)throw new InvalidOperationException("Batch triangle index count is not divisible by three");
            if(indices.Any(i=>i<0||i>=vertices.Length))throw new InvalidOperationException("Batch triangle index is outside the vertex buffer");
            return indices.Select(i=>vertices[i]).ToArray();
        }
        static Vector3[] EmitPath(NewbridgeWorld.Map map,NewbridgeWorld.Feature path)
        {
            var go=new GameObject("Actual grounded path emitter");var world=go.AddComponent<NewbridgeWorld>();var type=typeof(NewbridgeWorld);
            try
            {
                type.GetField("workingMap",All).SetValue(world,map);type.GetMethod("IndexMap",All).Invoke(world,new object[]{map});
                var batch=Activator.CreateInstance(type.GetNestedType("Batch",All),All,null,new object[]{"Footpaths",null,false},null);
                for(int i=1;i<path.points.Length;i++)
                {
                    var a=path.points[i-1];var b=path.points[i];
                    var sa=(Vector3)type.GetMethod("Join",All).Invoke(null,new object[]{path.points,i-1});var sb=(Vector3)type.GetMethod("Join",All).Invoke(null,new object[]{path.points,i});
                    type.GetMethod("FootpathStrip",All).Invoke(world,new object[]{batch,path,a,b,sa,sb,path.width*.5f});
                }
                return BatchTriangles(batch);
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        static Vector3[] EmitFurniture(NewbridgeWorld.Map map)
        {
            var go=new GameObject("Actual railway furniture emitter");var world=go.AddComponent<NewbridgeWorld>();var type=typeof(NewbridgeWorld);
            try
            {
                var batches=Enumerable.Range(0,4).Select(i=>Activator.CreateInstance(type.GetNestedType("Batch",All),All,null,new object[]{"Furniture",null,false},null)).ToArray();
                var rows=(IEnumerator)type.GetMethod("AppendRailwayFurniture",All).Invoke(world,new object[]{map,new Vector2Int(2,2),batches[0],batches[1],batches[2],batches[3]});while(rows.MoveNext()){}
                var result=new List<Vector3>();foreach(var batch in batches.Take(3))
                    result.AddRange(BatchTriangles(batch));
                return result.ToArray();
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        static PathsD TopFootprint(Vector3[] vertices)
        {
            var paths=new PathsD();for(int i=0;i+2<vertices.Length;i+=3)
            {var a=vertices[i];var b=vertices[i+1];var c=vertices[i+2];if(Mathf.Abs(Vector3.Cross(b-a,c-a).y)>.000001f)paths.Add(new PathD(new[]{new PointD(a.x,a.z),new PointD(b.x,b.z),new PointD(c.x,c.z)}));}
            foreach(var path in paths)if(Clipper.Area(path)<0)path.Reverse();return Clipper.Union(paths,new PathsD(),FillRule.NonZero,3);
        }
        static void VerifyNarrowBands()
        {
            foreach(double shift in new[]{0d,128.333,-64.001,4096.125})
            {
                var line=new PathsD{new PathD{new PointD(shift,shift),new PointD(shift,shift+2)}};
                var old=Clipper.InflatePaths(line,.002,JoinType.Miter,EndType.Butt,3);
                var corrected=Clipper.InflatePaths(line,.002,JoinType.Miter,EndType.Butt,miterLimit:3,precision:3);
                Check(Math.Abs(Clipper.Area(old))<.000001,"old positional3 is miterLimit and rounds2mm band away");
                Check(Math.Abs(Clipper.Area(corrected)-.008)<.000001,"explicit precision3 retains complete translated2mm side band");
                Check(corrected.SelectMany(p=>p).All(v=>v.x>=shift-.00251&&v.x<=shift+.00251&&v.y>=shift-.00051&&v.y<=shift+2.00051),"guard band stays narrow with original butt ends at translated boundaries");
            }
            var map=T();var baseline=NewbridgeWorld.PlanJunctionPaving(map);
            map.railwayPlatforms=new[]{new NewbridgeWorld.RailwayPlatform{minX=132,minZ=132,maxX=134,maxZ=134,depth=.35f,outline=new[]{P(4.9f,4.1f),P(4.9f,5.1f)}}};
            var actual=EmitFurniture(map);Check(actual.Length>=4&&actual.All(v=>Math.Abs(v.x-132.9f)<.00001f)&&actual.Min(v=>v.y)<-.34f&&actual.Max(v=>v.y)==0,"actual producer emits a vertical platform-side quad, not added guard-width geometry");
            var records=(IEnumerable)typeof(NewbridgeWorld).GetMethod("RailwayPavingObstacles",All).Invoke(null,new object[]{map});var band=new PathsD();
            foreach(var record in records)band.AddRange((PathsD)record.GetType().GetField("footprint",All).GetValue(record));
            Check(Math.Abs(Clipper.Area(band)-.004)<.000001&&Overlap(baseline,band)>.0039,"complete actual side band has causal positive baseline asphalt overlap");
            Check(Overlap(NewbridgeWorld.PlanJunctionPaving(map),band)<.000001,"corrected whole-circle/final-hull guard clears the complete vertical side band");
            Check(actual.SequenceEqual(EmitFurniture(map)),"numeric guard correction leaves actual producer vertices unchanged");
            foreach(var v in map.railwayPlatforms[0].outline.Select((p,i)=>(p,i)).ToArray())map.railwayPlatforms[0].outline[v.i]=v.p+Vector3.up*10;
            Check(Math.Abs(Area(NewbridgeWorld.PlanJunctionPaving(map))-Area(baseline))<.000001,"clear upper platform side retains independent flare");
        }
        public static void Run()
        {
            var control=T();var baseline=NewbridgeWorld.PlanJunctionPaving(control);var map=T();var path=Path();Add(map,path);var footprint=Footprints(map);
            Check(Math.Abs(Clipper.Area(footprint)-1.2)<.002,"actual shared path layout retains the full 1.2 sqm rectangle, despite centreline Y=100");
            Check(Overlap(baseline,footprint)>1.19,"baseline asphalt positively overlaps all of the actual path footprint");
            map.preparedPaving=baseline;
            var emitted=EmitPath(map,path);var emittedFootprint=TopFootprint(emitted);
            Check(emitted.Length>0&&emitted.Any(p=>Mathf.Abs(p.y-.1f)<.0001f),"actual FootpathStrip/GroundedPathQuad emits raised top H+.10 despite prepared centreline Y=100");
            Check(Math.Abs(Clipper.Area(Clipper.Xor(emittedFootprint,footprint,FillRule.NonZero,3)))<.00001,"actual terrain-triangle emitter and shared layout footprint agree");
            Check(Overlap(baseline,emittedFootprint)>1.19,"baseline overlap is against actual emitted top triangles");
            map.preparedPaving=null;
            var constrained=NewbridgeWorld.PlanJunctionPaving(map);Check(Overlap(constrained,footprint)<.000001,"whole circle and final hull exclude mapped pavement");Check(Area(constrained)<Area(baseline),"causal correction reduces asphalt");
            Check(Math.Abs(Clipper.Area(Footprints(map))-1.2)<.002,"planning preserves legitimate mapped path");
            foreach(string level in new string[]{null,"","0"}){map=T();path=Path();path.level=level;Add(map,path);Check(Overlap(NewbridgeWorld.PlanJunctionPaving(map),Footprints(map))<.000001,"null/empty/zero ground semantics agree");}
            for(int variant=0;variant<4;variant++)
            {
                map=T();path=Path();if(variant==0)path.bridge=true;if(variant==1)path.tunnel=true;if(variant==2)path.layer=1;if(variant==3)path.level="1";Add(map,path);
                Check(Footprints(map).Count==0&&Math.Abs(Area(NewbridgeWorld.PlanJunctionPaving(map))-Area(baseline))<.000001,"independent non-ground path is not ground pavement");
            }
            map=T();Add(map,Feature("tail","path",1,P(0,0),P(0,3)));Check(Footprints(map).Count==0,"old-road connectivity segment wholly removed by real producer is not a phantom blocker");
            foreach(var shape in new[]{new[]{P(3,0),P(6,8)},new[]{P(4.5f,4.6f),P(6,6),P(4,9)},new[]{P(-100,4.6f),P(100,4.6f)}})
            {
                map=T();Add(map,Feature("shape","path",.3f,shape));footprint=Footprints(map);Check(Overlap(NewbridgeWorld.PlanJunctionPaving(map),footprint)<.000001,"skew/bend miter/narrow long crossing actual rows exclude final asphalt");
            }
            foreach(var shape in new[]{new[]{P(3,0),P(6,8)},new[]{P(4.5f,4.6f),P(6,6),P(4,9)}})
            {
                map=T();path=Feature("emitted","path",.7f,shape);Add(map,path);footprint=Footprints(map);
                var emittedShape=TopFootprint(EmitPath(map,path));Check(Math.Abs(Clipper.Area(Clipper.Xor(emittedShape,footprint,FillRule.NonZero,3)))<.002,"actual skew trim/bend miter emitter matches shared terrain footprint");
            }
            map=T();map.features[0].laneSections=new[]{new EarthUnscripted.RoadLaneSection{station=0,laneEdges=new[]{-2f,0,5f},pavedLeft=-2,pavedRight=5},new EarthUnscripted.RoadLaneSection{station=80,laneEdges=new[]{-2f,0,5f},pavedLeft=-2,pavedRight=5}};
            path=Feature("asym","path",.6f,P(3,1),P(8,8));Add(map,path);footprint=Footprints(map);Check(Overlap(NewbridgeWorld.PlanJunctionPaving(map),footprint)<.000001,"asymmetric profile uses real InsideRoad/OutsideRoad widths");
            map=T();map.coreMinX=0;map.coreMaxX=192;map.coreMinZ=0;map.coreMaxZ=192;Add(map,Feature("seam","path",1,P(63.5f,4.6f),P(65.7f,4.6f)));footprint=Footprints(map);Check(Math.Abs(Clipper.Area(footprint)-.5)<.002&&footprint.All(r=>r.All(p=>p.x<=192.001)),"actual source publication clip excludes exterior path");Check(Overlap(NewbridgeWorld.PlanJunctionPaving(map),footprint)<.000001,"source boundary clips constrain final asphalt");
            map=T();foreach(var road in map.features)for(int i=0;i<road.points.Length;i++){var p=road.points[i];p.y=(p.x-128)*.08f+(p.z-128)*.04f;road.points[i]=p;}
            path=Path();Add(map,path);footprint=Footprints(map);Check(Overlap(NewbridgeWorld.PlanJunctionPaving(map),footprint)<.000001,"graded source preserves produced path constraint without centreline height culling");
            foreach(float y in new[]{0f,10f})
            {
                map=T();map.railwayPlatforms=new[]{new NewbridgeWorld.RailwayPlatform{minX=132,minZ=132,maxX=134,maxZ=134,depth=.5f,triangles=new[]{P(4.5f,4.1f,y),P(5.7f,4.1f,y),P(5.7f,5.1f,y),P(4.5f,4.1f,y),P(5.7f,5.1f,y),P(4.5f,5.1f,y)}}};
                Check(Overlap(baseline,TopFootprint(EmitFurniture(map)))>.000001,"actual platform collision triangles overlap baseline asphalt");var rail=NewbridgeWorld.PlanJunctionPaving(map);Check(y==0?Area(rail)<Area(baseline):Math.Abs(Area(rail)-Area(baseline))<.000001,"actual platform slab blocks grade but clear upper deck remains independent");Check(y!=0||Overlap(rail,TopFootprint(EmitFurniture(map)))<.000001,"actual platform collider is clear of final asphalt");
                map=T();map.railwayPlatforms=new[]{new NewbridgeWorld.RailwayPlatform{minX=132,minZ=132,maxX=134,maxZ=134,roofTriangles=new[]{P(4.5f,4.1f,y),P(5.7f,4.1f,y),P(5.7f,5.1f,y)}}};Check(Overlap(baseline,TopFootprint(EmitFurniture(map)))>.000001,"actual furniture collision triangles overlap baseline asphalt");rail=NewbridgeWorld.PlanJunctionPaving(map);Check(y==0?Area(rail)<Area(baseline):Math.Abs(Area(rail)-Area(baseline))<.000001,"actual canopy underside respects occupation and clear overhead");Check(y!=0||Overlap(rail,TopFootprint(EmitFurniture(map)))<.000001,"actual canopy collider is clear of final asphalt");
                map=T();map.railwayBuffers=new[]{new NewbridgeWorld.RailwayBuffer{x=133,y=y,z=132.6f,dx=1,dz=0}};Check(Overlap(baseline,TopFootprint(EmitFurniture(map)))>.000001,"actual furniture collision triangles overlap baseline asphalt");rail=NewbridgeWorld.PlanJunctionPaving(map);Check(y==0?Area(rail)<Area(baseline):Math.Abs(Area(rail)-Area(baseline))<.000001,"actual buffer prisms respect occupation");Check(y!=0||Overlap(rail,TopFootprint(EmitFurniture(map)))<.000001,"actual buffer collider is clear of final asphalt");
                map=T();map.railwayPlatforms=new[]{new NewbridgeWorld.RailwayPlatform{minX=132,minZ=132,maxX=134,maxZ=134,posts=new[]{P(5,4.6f,y)},roofHeight=3}};Check(Overlap(baseline,TopFootprint(EmitFurniture(map)))>.000001,"actual furniture collision triangles overlap baseline asphalt");rail=NewbridgeWorld.PlanJunctionPaving(map);Check(y==0?Area(rail)<Area(baseline):Math.Abs(Area(rail)-Area(baseline))<.000001,"actual canopy post prism respects occupation");Check(y!=0||Overlap(rail,TopFootprint(EmitFurniture(map)))<.000001,"actual post collider is clear of final asphalt");
            }
            VerifyNarrowBands();
            Debug.Log("PRODUCED OBSTACLES PASS "+checks+" finite source-extraction checks");
        }
    }
}
