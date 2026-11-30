using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
    // Authored source/mesh-builder contracts only. Coordinator must compile/run;
    // exact actual cached/cooked PhysX baseline/regeneration is a separate test.
    public static class KIContinuationCapsContracts
    {
        const BindingFlags S=BindingFlags.Static|BindingFlags.NonPublic,I=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        const string Node="osm:6812974232",Bridge="726956642",Ground="38129679";
        static int checks;static void Need(bool value,string reason){checks++;if(!value)throw new InvalidDataException(reason);}
        static string Sha(string p){using var sha=SHA256.Create();using var f=File.OpenRead(p);return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
        static object Field(object a,string n)=>a.GetType().GetField(n,I).GetValue(a);
        static object Call(string name,params object[] args)=>(typeof(Native).GetMethod(name,S)??throw new MissingMethodException(name)).Invoke(null,args);
        static Native.Feature Clone(Native.Feature f)=>JsonUtility.FromJson<Native.Feature>(JsonUtility.ToJson(f));
        static Native.Map Pair(Native.Feature ground,Native.Feature bridge)=>new Native.Map{features=new[]{Clone(ground),Clone(bridge)},coreMinX=0,coreMaxX=1536,coreMinZ=-1536,coreMaxZ=0};
        static List<object> Caps(Native.Map source)
        {
            var result=new List<object>();var index=(IDictionary)typeof(Native.Map).GetField("bridgeContinuationCaps",I).GetValue(source);
            if(index==null)return result;
            foreach(DictionaryEntry cell in index)foreach(var cap in (IEnumerable)cell.Value)
                if(!result.Any(x=>(string)Field(x,"nodeId")== (string)Field(cap,"nodeId")))result.Add(cap);
            return result;
        }
        static bool Contains(Vector3 a,Vector3 b,Vector3 c,Vector3 p)
        {
            double ux=b.x-a.x,uz=b.z-a.z,vx=c.x-a.x,vz=c.z-a.z,px=p.x-a.x,pz=p.z-a.z,det=ux*vz-uz*vx;
            if(Math.Abs(det)<1e-12)return false;double u=(px*vz-pz*vx)/det,v=(ux*pz-uz*px)/det;return u>=-1e-7&&v>=-1e-7&&u+v<=1+1e-7;
        }
        static void Reject(Native.Feature g,Native.Feature b,string name,Action<Native.Map> mutation)
        {var source=Pair(g,b);mutation(source);Call("PrepareBridgeContinuationCaps",source);Need(Caps(source).Count==0,name);}
        static double Area(IList vertices)
        {double area=0;for(int i=0;i+2<vertices.Count;i+=3){var a=(Vector3)vertices[i];var b=(Vector3)vertices[i+1];var c=(Vector3)vertices[i+2];area+=Math.Abs((double)(b.x-a.x)*(c.z-a.z)-(double)(b.z-a.z)*(c.x-a.x))*.5;}return area;}
        static object Batch(string name)
        {var type=typeof(Native).GetNestedType("Batch",BindingFlags.NonPublic);return Activator.CreateInstance(type,I,null,new object[]{name,null,true},null);}
        static IList Vertices(object batch)=>(IList)batch.GetType().GetProperty("Vertices",I).GetValue(batch);
        static void ClipChecks(Native.Feature g,Native.Feature b)
        {
            var source=Pair(g,b);var shift=new Vector3(63,10,63)-source.features[0].points.Last();
            foreach(var feature in source.features)for(int i=0;i<feature.points.Length;i++)feature.points[i]+=shift;
            source.coreMinX=source.coreMinZ=0;source.coreMaxX=source.coreMaxZ=128;Call("PrepareBridgeContinuationCaps",source);
            var cap=Caps(source).Single();var node=(Vector3)Field(cap,"node");var first=(Vector3)Field(cap,"first");var second=(Vector3)Field(cap,"second");
            double expected=Math.Abs((double)(first.x-node.x)*(second.z-node.z)-(double)(first.z-node.z)*(second.x-node.x))*.5,total=0;
            foreach(int z in new[]{0,1})foreach(int x in new[]{0,1})
            {
                var road=Batch("KI actual clipped road builder");var structure=Batch("KI actual clipped bridge slab builder");Call("AppendBridgeContinuationCaps",road,structure,source,x*64f,z*64f);
                var vertices=Vertices(road);total+=Area(vertices);
                foreach(Vector3 p in vertices)Need(p.x>=x*64-.0001f&&p.x<=(x+1)*64+.0001f&&p.z>=z*64-.0001f&&p.z<=(z+1)*64+.0001f,"Every emitted road vertex belongs to exact destination chunk");
                foreach(Vector3 p in Vertices(structure))Need(p.y>=9.25f-.0001f&&p.y<=9.975f+.0001f,"Bridge slab retains existing .75m bottom/.025m top recipe");
            }
            Need(Math.Abs(total-expected)<.0001,"Summed clipped road positive area equals single fan; no missing or doubled chunk fragments");
            source.coreMaxX=64.5f;double limited=0;
            foreach(int z in new[]{0,1})foreach(int x in new[]{0,1})
            {
                var road=Batch("KI source-core clip");var structure=Batch("KI source-core slab clip");Call("AppendBridgeContinuationCaps",road,structure,source,x*64f,z*64f);var vertices=Vertices(road);limited+=Area(vertices);
                foreach(Vector3 p in vertices)Need(p.x<=64.5001f,"Borrowed source halo cannot emit beyond actual owned source core");
            }
            Need(limited>0&&limited<expected,"Actual source-core clip retains only owned fraction");
        }
        static void Check(string path,string expectedSha)
        {
            Need(Sha(path)==expectedSha,"Exact retained Prepared source SHA");var source=JsonUtility.FromJson<Native.Map>(File.ReadAllText(path));var g=source.features.Single(f=>f.sourceId==Ground);var b=source.features.Single(f=>f.sourceId==Bridge);
            Need(g.points.Last()==b.points.First()&&g.sourceNodeIds.Last()==Node&&b.sourceNodeIds.First()==Node,"Actual same mapped endpoint and height retained");
            Call("PrepareBridgeContinuationCaps",source);var caps=Caps(source);var cap=caps.Single(x=>(string)Field(x,"nodeId")==Node);
            Need(((Native.Feature)Field(cap,"owner")).sourceId==Bridge,"Structural continuation remains owned by mapped bridge");
            Need(Contains((Vector3)Field(cap,"node"),(Vector3)Field(cap,"first"),(Vector3)Field(cap,"second"),new Vector3(504.876373f,26.55921f,-59.94503f)),"Source-derived outer wedge covers actual failed native-ray XZ");
            int count=caps.Count;Call("PrepareBridgeContinuationCaps",source);Need(Caps(source).Count==count,"Derived endpoint index rebuild is idempotent on warm Prepared data");
            Reject(g,b,"Different mapped node despite same XZ rejected",m=>m.features[1].sourceNodeIds[0]="osm:999999999");
            Reject(g,b,"Artificial boundary ID rejected",m=>{m.features[0].sourceNodeIds[m.features[0].sourceNodeIds.Length-1]="boundary:6812974232";m.features[1].sourceNodeIds[0]="boundary:6812974232";});
            Reject(g,b,"Unidentified osm prefix rejected",m=>{m.features[0].sourceNodeIds[m.features[0].sourceNodeIds.Length-1]="osm:";m.features[1].sourceNodeIds[0]="osm:";});
            Reject(g,b,"Different real deck elevation rejected",m=>{var p=m.features[1].points[0];p.y-=7.4f;m.features[1].points[0]=p;});
            Reject(g,b,"Same node but different XZ rejected",m=>{var p=m.features[1].points[0];p.x+=.01f;m.features[1].points[0]=p;});
            Reject(g,b,"Unequal pavement widths rejected",m=>m.features[1].width+=.1f);
            Reject(g,b,"Separate shoulder cannot become running pavement",m=>m.features[1].shoulderRight=.5f);
            Reject(g,b,"Offset/median cross section rejected",m=>m.features[1].roadCentreOffset=.25f);
            Reject(g,b,"Lane-profile/taper sections deferred",m=>m.features[1].laneSections=new[]{new RoadLaneSection()});
            Reject(g,b,"Tunnel transition deferred",m=>m.features[0].tunnel=true);
            Reject(g,b,"Unknown layer bridge transition deferred",m=>m.features[1].layer=2);
            Reject(g,b,"Two bridges not mistaken for bridge-ground approach",m=>m.features[0].bridge=true);
            Reject(g,b,"Sharp angle deferred",m=>{var f=m.features[1];var d=g.points.Last()-g.points[g.points.Length-2];d.y=0;f.points[1]=f.points[0]+Quaternion.Euler(0,90,0)*d;});
            Reject(g,b,"Forward extension outside existing abutment domain deferred",m=>{var f=m.features[1];var d=g.points.Last()-g.points[g.points.Length-2];d.y=0;f.points[1]=f.points[0]+Quaternion.Euler(0,10,0)*d;});
            Reject(g,b,"Missing source-node alignment rejected",m=>m.features[1].sourceNodeIds=null);
            Reject(g,b,"Nonfinite adjacent direction rejected",m=>{var p=m.features[1].points[1];p.x=float.NaN;m.features[1].points[1]=p;});
            Reject(g,b,"Third interior road arm vetoes a two-arm closure",m=>{var node=m.features[0].points.Last();var third=new Native.Feature{category="road",id="third",sourceId="third",points=new[]{node-Vector3.forward,node,node+Vector3.forward},sourceNodeIds=new[]{"osm:111",Node,"osm:222"},width=10,travelWidth=10};m.features=new[]{m.features[0],m.features[1],third};});
            Reject(g,b,"One-way head-to-head pair deferred",m=>{Array.Reverse(m.features[1].points);Array.Reverse(m.features[1].sourceNodeIds);});
            ClipChecks(g,b);Need(Sha(path)==expectedSha,"Source Prepared bytes untouched by derived mesh/index fixture");
        }
        public static void Run()
        {
            string Arg(string name){var a=Environment.GetCommandLineArgs();int i=Array.IndexOf(a,name);if(i<0||i+1>=a.Length)throw new ArgumentException(name);return a[i+1];}
            string output=Arg("-earthCandidateReport");var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;Exception failure=null;checks=0;
            try{Need(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game participates");GameSession.SuppressAutomaticLaunch=true;Check(Arg("-earthContinuationPrepared"),Arg("-earthContinuationPreparedSha"));}
            catch(Exception error){failure=error;}
            finally{GameSession.SuppressAutomaticLaunch=suppressed;Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;}
            bool restored=Physics.simulationMode==mode&&Time.fixedDeltaTime==dt&&Time.timeScale==scale&&GameSession.SuppressAutomaticLaunch==suppressed;
            File.WriteAllText(output,new JObject{["status"]=failure==null&&restored?"passed":"failed",["checks"]=checks,["error"]=failure?.ToString(),["globalsRestoredBeforeExit"]=restored,["scope"]="Actual retained Prepared endpoint metadata, derived cap eligibility and original Batch destination/core clipping/structural-depth emission only. Authored offline geometry contracts; no cooked/native PhysX, full chunk regeneration, driver movement or performance acceptance."}.ToString());
            if(failure!=null)Debug.LogException(failure);EditorApplication.Exit(failure==null&&restored?0:1);
        }
    }
}
