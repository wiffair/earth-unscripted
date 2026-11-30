using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Clipper2Lib;
using UnityEditor;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    /// <summary>Actual consumer versus frozen pre-change query, including first
    /// owner/triangle/height and lazy outline effects. No timing claim.</summary>
    public static class JunctionPavingQueryVerification
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        static int checks,queries;
        static void Check(bool value,string why){if(!value)throw new InvalidDataException("Paving query: "+why);checks++;}
        static object Call(object target,string method,params object[] args)=>typeof(W).GetMethod(method,F).Invoke(target,args);
        static W.Feature Feature(string id,string node,Vector3 anchor)=>new W.Feature{id=id,sourceId=id,category="road",level="0",points=new[]{anchor,anchor+Vector3.right},sourceNodeIds=new[]{node,"osm:far-"+id}};
        static W.PavingOwnership Owner(string node,Vector3 anchor,params string[] ids)
        {
            var members=ids.Select(id=>(Feature(id,node,anchor),0)).ToArray();
            return (W.PavingOwnership)typeof(W.PavingOwnership).GetConstructors(F).Single().Invoke(new object[]{node,members,0});
        }
        static W.PavingPatch Triangle(W.PavingOwnership owner,float x,float z,float height,bool island=false)
        {
            var result=new W.PavingPatch{outline=new PathD{new PointD(x-1,z-1),new PointD(x+1,z-1),new PointD(x,z+1)},island=island};
            typeof(W.PavingPatch).GetProperty("Ownership",F).SetValue(result,owner);
            // Deliberately graded per-triangle planes exercise the actual height
            // interpolation without reaching unrelated terrain/source planners.
            typeof(W.PavingPatch).GetField("surfaceHeights",F).SetValue(result,new[]{height,height+.25f,height+.75f});
            return result;
        }
        static W.Map Map(List<W.PavingPatch> patches)
        {
            var map=new W.Map{minX=-128,minZ=-128,maxX=128,maxZ=128,coreMinX=-128,coreMinZ=-128,coreMaxX=128,coreMaxZ=128,features=Array.Empty<W.Feature>(),preparedPaving=patches};
            typeof(W).GetMethod("PrepareJunctionPaving",F).Invoke(null,new object[]{map});return map;
        }
        static void Select(W world,W.Map map)=>typeof(W).GetField("workingMap",F).SetValue(world,map);
        // Frozen actual pre-change query and linear membership semantics; retain
        // the production index, Contains and height evaluator for exact geometry.
        static bool Legacy(W world,float x,float z,string source,int layer,bool bridge,bool tunnel,out W.PavingPatch patch,out float height)
        {
            patch=null;height=0;var patches=(List<W.PavingPatch>)Call(world,"PavingAt",x,z);if(patches==null)return false;
            foreach(var candidate in patches)
            {
                if(candidate.island||candidate.Ownership==null||!PavingOwnershipMembershipVerification.LegacySupports(candidate.Ownership,source,layer,bridge,tunnel)||!candidate.Contains(x,z))continue;
                patch=candidate;height=(float)Call(world,"PavingHeight",candidate,x,z);return true;
            }
            return false;
        }
        static void Equivalent(W world,W.Map map,float x,float z,string source,int layer,bool bridge,bool tunnel,bool lazy=false)
        {
            // Ordinary published maps have prepared integer outlines and exact
            // integer bounds. Exercise that actual accelerated path by default.
            // Separately clear lazy caches to prove its fail-open compatibility.
            if(lazy)foreach(var p in map.preparedPaving)p.integerOutline=null;
            bool expected=Legacy(world,x,z,source,layer,bridge,tunnel,out var first,out float height);
            var expectedLazy=map.preparedPaving.Select(p=>p.integerOutline!=null).ToArray();
            if(lazy)foreach(var p in map.preparedPaving)p.integerOutline=null;
            bool actual=world.TryJunctionPaving(x,z,source,layer,bridge,tunnel,out var found,out float foundHeight);
            Check(actual==expected,"presence agrees with original query");
            Check(ReferenceEquals(first,found),"same first triangle/owner, not merely equal-looking asphalt");
            Check(BitConverter.SingleToInt32Bits(height)==BitConverter.SingleToInt32Bits(foundHeight),"bit-exact actual graded-plane height/default");
            Check(expectedLazy.SequenceEqual(map.preparedPaving.Select(p=>p.integerOutline!=null)),"same owner-before-polygon lazy initialization");queries++;
        }
        static bool BoundsMayContain(W.PavingPatch patch,Point64 point)=>(bool)typeof(W.PavingPatch).GetMethod("MayContainQueryPoint",F).Invoke(patch,new object[]{point});
        static void QuantizedBounds(W world)
        {
            var owner=Owner("osm:bounds",Vector3.zero,"bounds");
            // Double source vertices deliberately straddle Clipper's 1mm
            // rounding boundaries; query inputs remain actual production floats.
            foreach(double origin in new[]{-1000000.0,-64.00051,-.00051,0,.00049,63.99951,1000000.0})
            {
                var patch=Triangle(owner,0,0,10);
                patch.outline=new PathD{new PointD(origin-.01049,origin-.01051),new PointD(origin+.01051,origin-.01051),new PointD(origin,origin+.01049)};
                var map=Map(new List<W.PavingPatch>{patch});Select(world,map);
                foreach(double dx in new[]{-.012,-.01101,-.01051,-.0105,-.01049,-.00101,-.00051,-.0005,-.00049,0,.00049,.0005,.00051,.00101,.01049,.0105,.01051,.01101,.012})
                    foreach(double dz in new[]{-.012,-.01051,-.0105,-.01049,-.00051,0,.00051,.01049,.0105,.01051,.012})
                    {
                        float x=(float)(origin+dx),z=(float)(origin+dz);
                        var point=new Point64(new PointD(x,z),1000);
                        bool polygon=patch.Contains(x,z),broad=BoundsMayContain(patch,point);
                        Check(!polygon||broad,"exact quantized bounds never reject a polygon boundary/interior");
                        Equivalent(world,map,x,z,"bounds",0,false,false);
                        Equivalent(world,map,x,z,"foreign",0,false,false);
                    }
                var outside=new Point64(new PointD(origin+2,origin+2),1000);
                Check(!BoundsMayContain(patch,outside),"prepared bounds actually reject far points");
                // A missing/replaced lazy outline must invalidate the bounds
                // witness rather than trust default/stale min/max fields.
                patch.integerOutline=null;
                Check(BoundsMayContain(patch,outside),"missing outline fails open");
                Equivalent(world,map,(float)origin,(float)origin,"bounds",0,false,false,true);
                patch.integerOutline=new Path64{new Point64(-2000000000,-2000000000),new Point64(2000000000,-2000000000),new Point64(0,2000000000)};
                Check(BoundsMayContain(patch,outside),"replaced outline fails open");
                Equivalent(world,map,(float)origin,(float)origin,"bounds",0,false,false);
            }
        }
        static List<W.PavingPatch> ForSource(W world,float x,float z,string source)
            =>(List<W.PavingPatch>)Call(world,"PavingForSourceAt",x,z,source);
        static void SourceIndex(W world)
        {
            var a=Owner("osm:index-A",Vector3.zero,"index-A","shared");
            var b=Owner("osm:index-B",Vector3.up*8,"index-B","shared");
            var firstB=Triangle(b,0,0,8);var firstA=Triangle(a,0,0,1);
            var patches=new List<W.PavingPatch>();
            for(int i=0;i<256;i++)patches.Add(Triangle(Owner("osm:foreign-"+i,Vector3.zero,"foreign-"+i),2+i*.1f,2,2));
            patches.Add(firstB);patches.Add(firstA);patches.Add(Triangle(b,0,0,9));patches.Add(Triangle(a,0,0,2));
            patches.Add(Triangle(a,-64.1f,-64.1f,3));patches.Add(Triangle(b,64.1f,64.1f,4));
            var map=Map(patches);Select(world,map);
            foreach(var point in new[]{new Vector2(0,0),new Vector2(-64.1f,-64.1f),new Vector2(64.1f,64.1f)})
                foreach(var id in new[]{"index-A","index-B","shared","INDEX-A","foreign-127","missing","",null})
                {
                    var coarse=(List<W.PavingPatch>)Call(world,"PavingAt",point.x,point.y);
                    var expected=coarse?.Where(p=>!p.island&&p.Ownership!=null&&PavingOwnershipMembershipVerification.LegacySupports(p.Ownership,id,0,false,false)).ToArray()??Array.Empty<W.PavingPatch>();
                    var indexed=ForSource(world,point.x,point.y,id);
                    Check(expected.SequenceEqual(indexed??new List<W.PavingPatch>()),"inverse membership preserves exact original per-cell candidate order");
                    Equivalent(world,map,point.x,point.y,id,0,false,false);
                }
            Check(ForSource(world,0,0,"index-A").Count==2,"prepared lookup omits 256 unrelated owners without scanning their membership per query");
            Check(world.TryJunctionPaving(0,0,"shared",0,false,false,out var first,out _)&&ReferenceEquals(first,firstB),"multi-source index preserves first overlapping deck candidate");
            var dictionary=map.paving;var key=new Vector2Int(0,0);var originalCell=dictionary[key];
            // Whole-dictionary replacement must not borrow the prepared index.
            map.paving=new Dictionary<Vector2Int,List<W.PavingPatch>>(dictionary);
            Check(ReferenceEquals(ForSource(world,0,0,"missing"),originalCell),"replacement dictionary falls back to original coarse query");
            Equivalent(world,map,0,0,"index-A",0,false,false);
            map.paving=dictionary;
            // Replacing one cell under the same dictionary (including a new
            // owner not in its old inverse membership) also fails open.
            var replacement=Triangle(Owner("osm:changed",Vector3.zero,"changed"),0,0,20);
            var replaced=new List<W.PavingPatch>{replacement};dictionary[key]=replaced;
            Check(ReferenceEquals(ForSource(world,0,0,"changed"),replaced),"replacement cell list falls back");
            Equivalent(world,map,0,0,"changed",0,false,false);Equivalent(world,map,0,0,"index-A",0,false,false);
            dictionary[key]=originalCell;
            originalCell.Add(replacement);
            Check(ReferenceEquals(ForSource(world,0,0,"changed"),originalCell),"in-place appended cell detects count change and falls back");
            Equivalent(world,map,0,0,"changed",0,false,false);originalCell.RemoveAt(originalCell.Count-1);
            // A new cell added after the prepared index must not become a false
            // miss. No static index exists for this structurally changed cell.
            var newKey=new Vector2Int(1,0);var oldNewCell=dictionary.TryGetValue(newKey,out var saved)?saved:null;
            var added=new List<W.PavingPatch>{Triangle(Owner("osm:new-cell",Vector3.zero,"new-cell"),70,0,7)};dictionary[newKey]=added;
            Check(ReferenceEquals(ForSource(world,70,0,"new-cell"),added),"new/replaced cell falls back");
            Equivalent(world,map,70,0,"new-cell",0,false,false);
            if(oldNewCell==null)dictionary.Remove(newKey);else dictionary[newKey]=oldNewCell;
            // No prepare/index at all: preserve existing public Map.paving use.
            var unprepared=new W.Map{features=Array.Empty<W.Feature>(),paving=new Dictionary<Vector2Int,List<W.PavingPatch>>{{key,new List<W.PavingPatch>{replacement}}}};Select(world,unprepared);
            Check(ReferenceEquals(ForSource(world,0,0,"changed"),unprepared.paving[key]),"unprepared map falls back without constructing an index in the query");
            // This manual fixture provides the legacy coarse cell, and the
            // query performs its same original lazy polygon initialization.
            unprepared.preparedPaving=unprepared.paving[key];Equivalent(world,unprepared,0,0,"changed",0,false,false,true);
            // Actual encoded/restored ownership is also indexed through normal
            // PrepareJunctionPaving, not an invented serialized inverse table.
            var features=new[]{Feature("cache-A","osm:cache",Vector3.zero),Feature("cache-B","osm:cache",Vector3.zero)};foreach(var f in features)f.width=6;
            var cacheMap=new W.Map{features=features};var owners=(W.PavingOwnership[])Call(null,"PavingOwners",cacheMap);Check(owners.Length==1,"cache fixture actual shared-node owner");
            var patch=Triangle(owners[0],0,0,4);byte[] metadata=(byte[])Call(null,"EncodePavingMetadata",cacheMap,new List<W.PavingPatch>{patch});
            var parts=new[]{new EarthUnscripted.NewbridgePrototype.FinishedGeometryStore.Part{vertices=new[]{new Vector3(-1,0,-1),new Vector3(1,0,-1),new Vector3(0,0,1)},normals=new[]{Vector3.up,Vector3.up,Vector3.up},indices=new[]{0,1,2},metadata=metadata},new EarthUnscripted.NewbridgePrototype.FinishedGeometryStore.Part{vertices=Array.Empty<Vector3>(),normals=Array.Empty<Vector3>(),indices=Array.Empty<int>()}};
            var restoreArgs=new object[]{cacheMap,parts,null};Check((bool)typeof(W).GetMethod("RestorePavingCache",F).Invoke(null,restoreArgs),"actual cache metadata restores before inverse indexing");
            cacheMap.preparedPaving=(List<W.PavingPatch>)restoreArgs[2];foreach(var restored in cacheMap.preparedPaving)typeof(W.PavingPatch).GetField("surfaceHeights",F).SetValue(restored,new[]{4f,4.25f,4.75f});
            typeof(W).GetMethod("PrepareJunctionPaving",F).Invoke(null,new object[]{cacheMap});Select(world,cacheMap);
            foreach(var id in new[]{"cache-A","cache-B","missing",null})Equivalent(world,cacheMap,0,0,id,0,false,false);
            Check(ForSource(world,0,0,"cache-A").Count==1&&ForSource(world,0,0,"missing")==null,"restored owners produce exact source candidates/misses");
        }
        public static void Run()
        {
            PavingOwnershipMembershipVerification.Run();
            checks=queries=0;
            var root=new GameObject("Paving ownership run query fixture");var world=root.AddComponent<W>();world.enabled=false;
            try
            {
                var a=Owner("osm:node-A",Vector3.zero,"source-A","common");
                var b=Owner("osm:node-B",Vector3.up*8,"source-B","common");
                var patches=new List<W.PavingPatch>{Triangle(a,0,0,30,true),Triangle(null,0,0,40)};
                for(int i=0;i<32;i++)patches.Add(Triangle(a,2+i*.15f,2,1));
                // A/B/A/B/A runs in one real cell. Queries must reset their
                // last-owner result on each transition, not reuse first A for B.
                var firstB=Triangle(b,0,0,8);patches.Add(firstB);
                for(int i=0;i<8;i++)patches.Add(Triangle(a,4+i*.1f,4,2));
                var firstA=Triangle(a,0,0,1);patches.Add(firstA);
                patches.Add(Triangle(b,0,0,10));patches.Add(Triangle(a,0,0,20));
                var map=Map(patches);Select(world,map);
                foreach(var source in new string[]{"source-A","source-B","common","foreign","SOURCE-A","",null})
                    foreach(int layer in new[]{-1,0,1})foreach(bool bridge in new[]{false,true})foreach(bool tunnel in new[]{false,true})
                    {
                        // Vertices/edges include fixed-point half-millimetre
                        // thresholds; distant and negative cells include misses.
                        foreach(var point in new[]{new Vector2(0,0),new Vector2(-1,-1),new Vector2(0,1),new Vector2(1,-1),new Vector2(1.00049f,-1),new Vector2(1.00051f,-1),new Vector2(-.50049f,0),new Vector2(-.50051f,0),new Vector2(2.2f,2),new Vector2(5,4),new Vector2(-64,-64),new Vector2(64,64)})
                            Equivalent(world,map,point.x,point.y,source,layer,bridge,tunnel);
                    }
                for(int iz=0;iz<=32;iz++)for(int ix=0;ix<=32;ix++)
                    foreach(var source in new[]{"source-A","source-B","common","foreign"})
                        Equivalent(world,map,-1.5f+ix*.25f,-1.5f+iz*.25f,source,0,false,false);
                Check(world.TryJunctionPaving(0,0,"source-A",0,false,false,out var pa,out _)&&ReferenceEquals(pa,firstA),"A/B/A unsupported B cannot borrow A membership");
                Check(world.TryJunctionPaving(0,0,"source-B",0,false,false,out var pb,out _)&&ReferenceEquals(pb,firstB),"A/B/A supported B does not reuse rejected A");
                Check(world.TryJunctionPaving(0,0,"common",0,false,false,out var pc,out _)&&ReferenceEquals(pc,firstB),"overlapping common members preserve original first patch even at another height");
                // Change both query source and publication while reusing this
                // exact world. There must be no cross-query/old-owner cache.
                var replacement=Map(new List<W.PavingPatch>{Triangle(Owner("osm:node-A",Vector3.zero,"replacement","other"),0,0,70)});Select(world,replacement);
                Equivalent(world,replacement,0,0,"source-A",0,false,false);Equivalent(world,replacement,0,0,"replacement",0,false,false);
                Check(!world.TryJunctionPaving(0,0,"source-A",0,false,false,out _,out _),"replacement publication cannot retain old source membership");
                Select(world,map);Equivalent(world,map,0,0,"source-A",0,false,false);
                Check(a.SupportsNodes("source-A",0,false,false,new[]{"osm:node-A"},new[]{Vector3.zero}),"exact source/node anchor remains supported");
                Check(!a.SupportsNodes("source-A",0,false,false,new[]{"osm:foreign"},new[]{Vector3.zero})&&!a.SupportsNodes("source-A",0,false,false,new[]{"osm:node-A"},new[]{Vector3.up*8}),"same source with foreign node or deck cannot borrow ownership");
                // One dense source membership with consecutive triangles tests
                // the measured string-index path without a timing assertion.
                var dense=Owner("osm:dense",Vector3.zero,Enumerable.Range(0,128).Select(i=>"dense-"+i.ToString("D3")).ToArray());
                var denseMap=Map(Enumerable.Range(0,96).Select(i=>Triangle(dense,2+i*.1f,2,4)).Concat(new[]{Triangle(dense,0,0,5)}).ToList());Select(world,denseMap);
                foreach(var id in new[]{"dense-000","dense-127","missing",null})Equivalent(world,denseMap,0,0,id,0,false,false);
                // Unprepared/lazy polygons retain original behaviour as well.
                Select(world,map);
                Equivalent(world,map,0,0,"source-A",0,false,false,true);
                Equivalent(world,map,30,30,"source-B",0,false,false,true);
                QuantizedBounds(world);
                SourceIndex(world);
                Debug.Log("PAVING QUERY CONTRACT PASS checks="+checks+" original/actual queries="+queries+"; exact integer bounds and prepared/lazy queries; no native performance claim");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
        public static void Batch()
        {
            try{Run();EditorApplication.Exit(0);}
            catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }
    }
}
