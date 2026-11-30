using System;using System.Collections;using System.Diagnostics;using System.Threading.Tasks;using UnityEngine;using UnityEngine.Rendering;
namespace EarthUnscripted.NewbridgePrototype
{
 public sealed partial class NewbridgeWorld
 {
#if UNITY_EDITOR
  public static Newtonsoft.Json.Linq.JObject VerifySlicedMeshPublication()
  {
   var root=new GameObject("Mesh publication regression");var old=new Batch("Atomic reference",null,false);var sliced=new Batch("Sliced candidate",null,false);
   try
   {
    for(int x=0;x<100;x++)for(int z=0;z<100;z++)
    {var a=new Vector3(x,(float)Math.Sin(x*.1+z*.13)*2,z);var b=new Vector3(x+1,(float)Math.Sin((x+1)*.1+z*.13)*2,z);var c=new Vector3(x+1,(float)Math.Sin((x+1)*.1+(z+1)*.13)*2,z+1);var d=new Vector3(x,(float)Math.Sin(x*.1+(z+1)*.13)*2,z+1);old.Quad(a,b,c,d);sliced.Quad(a,b,c,d);}
    var atomicWatch=Stopwatch.StartNew();old.PublishVisual(root.transform,new ChunkTiming());double atomic=atomicWatch.Elapsed.TotalMilliseconds;
    double maximum=0,total=0;int yields=0;var iterator=sliced.PublishSliced(root.transform,new ChunkTiming(),false,(stage,ms)=>{maximum=Math.Max(maximum,ms);total+=ms;});
    while(iterator.MoveNext()){yields++;System.Threading.Thread.Sleep(1);}
    var expected=old.Capture();var actual=sliced.CaptureNumeric();
    if(expected.vertices.Length!=actual.vertices.Length||expected.indices.Length!=actual.indices.Length||expected.normals.Length!=actual.normals.Length)throw new Exception("Sliced geometry dimensions changed");
    float normalError=0;for(int i=0;i<expected.vertices.Length;i++){if(expected.vertices[i]!=actual.vertices[i])throw new Exception("Sliced mesh vertices changed");normalError=Mathf.Max(normalError,Vector3.Distance(expected.normals[i],actual.normals[i]));}
    for(int i=0;i<expected.indices.Length;i++)if(expected.indices[i]!=actual.indices[i])throw new Exception("Sliced mesh indices changed");
    if(normalError>.00001f)throw new Exception("Worker normals differ from Unity: "+normalError);
    if(yields<3)throw new Exception("Large mesh upload did not yield between stages");
    return new Newtonsoft.Json.Linq.JObject{["vertices"]=actual.vertices.Length,["triangles"]=actual.indices.Length/3,["atomicReferenceMs"]=atomic,["maximumSlicedMainStageMs"]=maximum,["slicedTotalMainMs"]=total,["yieldCount"]=yields,["maximumNormalError"]=normalError,["verticesAndIndicesExact"]=true};
   }
   finally{UnityEngine.Object.DestroyImmediate(root);}
  }
#endif
  sealed partial class Batch
  {
   public Batch(string name,Material material,System.Collections.Generic.List<Vector3> frozenVertices,System.Collections.Generic.List<int> frozenIndices):this(name,material,false){vertices=frozenVertices;triangles=frozenIndices;}
   struct UploadGeometry {public Vector3[] normals;public Bounds bounds;}
   UploadGeometry PrepareUploadGeometry()
   {
    var normals=restoredNormals??new Vector3[vertices.Count];var min=vertices[0];var max=min;
    for(int i=1;i<vertices.Count;i++){var p=vertices[i];min=Vector3.Min(min,p);max=Vector3.Max(max,p);}
    if(restoredNormals==null)
    {
     for(int i=0;i<triangles.Count;i+=3)
     {int a=triangles[i],b=triangles[i+1],c=triangles[i+2];var n=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);normals[a]+=n;normals[b]+=n;normals[c]+=n;}
     for(int i=0;i<normals.Length;i++)normals[i]=normals[i].normalized;
    }
    return new UploadGeometry{normals=normals,bounds=new Bounds((min+max)*.5f,max-min)};
   }
   public FinishedGeometryStore.Part CaptureNumeric()=>vertices.Count>0&&restoredNormals!=null
    ?new FinishedGeometryStore.Part{vertices=vertices.ToArray(),normals=restoredNormals,indices=triangles.ToArray()}
    :new FinishedGeometryStore.Part{vertices=Array.Empty<Vector3>(),normals=Array.Empty<Vector3>(),indices=Array.Empty<int>()};
   // No Unity objects cross the worker boundary. Numeric lists are immutable
   // from entry until publication completes. Scene/collider ownership is unchanged.
   public IEnumerator PublishSliced(Transform root,ChunkTiming timing,bool startCollider,Action<string,double> record)
   {
    if(vertices.Count==0)yield break;
    var preparing=Task.Run(PrepareUploadGeometry);while(!preparing.IsCompleted)yield return null;
    var prepared=preparing.GetAwaiter().GetResult();restoredNormals=prepared.normals;
    var watch=Stopwatch.StartNew();var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
    var obj=new GameObject(name);obj.transform.SetParent(root,false);
    meshOwner=obj.AddComponent<EarthUnscripted.GeneratedMeshOwner>();meshOwner.Mesh=mesh;
    mesh.SetVertices(vertices);record("Mesh vertices",watch.Elapsed.TotalMilliseconds);
    // The old path performed vertices/indices/normals/bounds plus object setup
    // atomically. Large uploads now leave a render/input opportunity between steps.
    if(vertices.Count>=8192){yield return null;watch.Restart();}else watch.Restart();
    mesh.SetTriangles(triangles,0,false);record("Mesh indices",watch.Elapsed.TotalMilliseconds);
    if(vertices.Count>=8192){yield return null;watch.Restart();}else watch.Restart();
    mesh.SetNormals(prepared.normals);mesh.bounds=prepared.bounds;publishedMesh=mesh;
    record("Mesh normals and bounds",watch.Elapsed.TotalMilliseconds);
    if(vertices.Count>=8192){yield return null;watch.Restart();}else watch.Restart();
    if(collision)EarthUnscripted.VehicleObstacleWheels.MarkSuspensionSurface(obj,name);
    if(collision){bakedCollider=obj.AddComponent<MeshCollider>();bakedMesh=mesh;}
    obj.AddComponent<MeshFilter>().sharedMesh=mesh;
    obj.AddComponent<MeshRenderer>().sharedMaterial=material;
    if(collision&&startCollider){var bakeWatch=Stopwatch.StartNew();StartColliderBake();timing.colliderMilliseconds+=bakeWatch.Elapsed.TotalMilliseconds;}
    timing.vertices+=vertices.Count;timing.triangles+=triangles.Count/3;
    record("Mesh object publication",watch.Elapsed.TotalMilliseconds);
   }
  }
 }
}
