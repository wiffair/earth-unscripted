using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using EarthUnscripted.Generation;
using EarthUnscripted.NewbridgePrototype;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    /// <summary>Private saved-source replay; no provider acquisition or player/drive launch.</summary>
    public static class Generation33bVerification
    {
        const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly Type World = typeof(NewbridgeWorld);
        static readonly List<string> checks = new List<string>();
        static string AttemptSuffix => int.TryParse(Environment.GetEnvironmentVariable("EARTH33B_CHECK_ATTEMPT"),out int value)&&value>0?"-"+value:"";
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "../../.."));
        static object Field(object owner, string name) => owner.GetType().GetField(name, Hidden).GetValue(owner);
        static void Set(object owner, string name, object value) => owner.GetType().GetField(name, Hidden).SetValue(owner, value);
        static object Call(object owner, string name, params object[] arguments) =>
            (owner as Type ?? owner.GetType()).GetMethod(name, Hidden).Invoke(owner is Type ? null : owner, arguments);
        static void Require(bool value, string name) { if (!value) throw new Exception(name); checks.Add(name); }
        static string Hash(byte[] bytes) => EwcPackageReader.Hash(bytes);
        static float fixtureGround;
        static int fixtureGroundCalls;
        static bool FixturePaving(float x,float z,out float height){fixtureGroundCalls++;height=fixtureGround;return true;}
        static void GroundMemoChecks()
        {
            var root=new GameObject("Owned ground revision acceptance");
            try
            {
                var world=root.AddComponent<NewbridgeWorld>();
                var contextType=World.GetNestedType("StructuralContext",Hidden);
                var context=Activator.CreateInstance(contextType,true);
                var query=contextType.GetField("PavedGround",Hidden);
                query.SetValue(context,Delegate.CreateDelegate(query.FieldType,typeof(Generation33bVerification).GetMethod("FixturePaving",Hidden)));
                Set(world,"runtimeStructuralContext",context);
                fixtureGround=3;fixtureGroundCalls=0;
                Call(world,"Ground",4f,4f);Call(world,"Ground",4f,4f);
                Require(fixtureGroundCalls==1,"same-context ground calculated once");
                fixtureGround=9;Set(world,"geometryRevision",(int)Field(world,"geometryRevision")+1);
                Require((float)Call(world,"Ground",4f,4f)==9&&fixtureGroundCalls==2,"geometry revision invalidates ground memo");
                fixtureGround=12;Set(world,"workingMap",new NewbridgeWorld.Map());
                Require((float)Call(world,"Ground",4f,4f)==12&&fixtureGroundCalls==3,"owner map invalidates ground memo");
                fixtureGround=13;Set(world,"roadWaterSourceRevision",(int)Field(world,"roadWaterSourceRevision")+1);
                Require((float)Call(world,"Ground",4f,4f)==13&&fixtureGroundCalls==4,"road source revision invalidates ground memo");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
        sealed class TrackedRows : IEnumerator, IDisposable
        {
            readonly object[] values; int index=-1;
            internal int Disposals;
            internal bool Throw;
            internal TrackedRows(params object[] items){values=items;}
            public bool MoveNext(){if(Throw)throw new InvalidOperationException("expected child failure");return ++index<values.Length;}
            public object Current=>values[index];
            public void Reset()=>throw new NotSupportedException();
            public void Dispose(){Disposals++;}
        }

        static void CoroutineChecks()
        {
            var root=new GameObject("Owned coroutine diagnostics acceptance");
            try
            {
                var world=root.AddComponent<NewbridgeWorld>();
                var direct=(IEnumerator)Call(world,"BuildChunkCore",new Vector2Int());
                var disabled=(IEnumerator)Call(world,"BuildChunk",new Vector2Int());
                Require(direct.GetType()==disabled.GetType(),"disabled capture returns original iterator type");
                (direct as IDisposable)?.Dispose();(disabled as IDisposable)?.Dispose();
                world.GenerationCapture=new GenerationDiagnostics(GenerationDiagnosticLevel.Summary);
                var child=new TrackedRows("child");var parent=new TrackedRows(child,"parent");
                var captured=(IEnumerator)Call(world,"CaptureChunk33b",parent,new Vector2Int());
                var observed=new List<string>();while(captured.MoveNext())observed.Add((string)captured.Current);
                Require(observed.SequenceEqual(new[]{"child","parent"})&&parent.Disposals==1&&child.Disposals==1,"nested capture forwards yields and disposes exactly once");
                child=new TrackedRows("child");parent=new TrackedRows(child,"parent");
                captured=(IEnumerator)Call(world,"CaptureChunk33b",parent,new Vector2Int());
                captured.MoveNext();((IDisposable)captured).Dispose();
                Require(parent.Disposals==1&&child.Disposals==1,"cancelled capture retires nested iterators");
                child=new TrackedRows(){Throw=true};parent=new TrackedRows(child);
                captured=(IEnumerator)Call(world,"CaptureChunk33b",parent,new Vector2Int());
                bool failed=false;try{captured.MoveNext();}catch(InvalidOperationException){failed=true;}
                Require(failed&&parent.Disposals==1&&child.Disposals==1,"failed child preserves exception and retires iterators");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

        static void ProfileChecks()
        {
            RoadLaneSection Section(float station,float left,float right)=>new RoadLaneSection{station=station,pavedLeft=left,pavedRight=right,laneEdges=new[]{left,right}};
            var feature=new NewbridgeWorld.Feature{points=new[]{Vector3.zero,new Vector3(10,0,0)},sourceStations=new[]{0f,10f},laneSections=new[]{Section(0,-2,2),Section(10,-4,6)}};
            for(int i=-32;i<=112;i++)
            {
                var point=new Vector3(i*.125f,1,.3f);
                feature.preparedProfileQueries=false;var direct=LaneProfile.At(feature,point);
                feature.preparedProfileQueries=true;var prepared=LaneProfile.At(feature,point);
                if(direct.PavedLeft!=prepared.PavedLeft||direct.PavedRight!=prepared.PavedRight||direct.PavedCentre!=prepared.PavedCentre)
                    throw new Exception("Prepared profile changed asymmetric transition at "+i);
            }
            checks.Add("exact prepared width/centre matches transition and endpoint queries");
            var middle=new Vector3(5,1,.3f);LaneProfile.At(feature,middle);
            feature.laneSections=new[]{Section(0,-5,5),Section(10,-5,5)};
            Require(LaneProfile.At(feature,middle).PavedWidth==10,"replaced profile invalidates prepared sample identity");
            feature.laneSections=new[]{Section(0,-2,2),Section(10,-4,6)};
            feature.points=new[]{new Vector3(10,0,0),new Vector3(20,0,0)};
            Require(LaneProfile.At(feature,middle).PavedWidth==4,"replaced points invalidate source-station preparation");
        }
        static string GeometryHash(object batch, float[,] grid, bool heightOnly = false)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                {
                    foreach (float height in grid) writer.Write(height);
                    if (!heightOnly)
                    {
                        foreach (var point in (List<Vector3>)Field(batch, "vertices")) { writer.Write(point.x); writer.Write(point.y); writer.Write(point.z); }
                        foreach (int index in (List<int>)Field(batch, "triangles")) writer.Write(index);
                    }
                }
                return Hash(stream.ToArray());
            }
        }

        static JObject Numeric(bool optimise, GenerationDiagnosticLevel level)
        {
            string directory = Root + "/Evidence/NumericFixture";
            byte[] bytes = File.ReadAllBytes(directory + "/11_-8.json");
            var fixture = JObject.Parse(File.ReadAllText(directory + "/fixture.json"));
            if (Hash(bytes) != (string)fixture["sourceSha256"]) throw new Exception("Numeric fixture source changed");
            var source = JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
            foreach (var feature in source.features) feature.preparedProfileQueries = optimise;
            Call(World, "InitializeSurfaceJoins", source);
            string oldKey = FinishedGeometryStore.Digest("junction-paving-owned-profile-produced-structures-v9|"
                + (string)fixture["savedGeometryIdentity"] + "|flares:False|" + Hash(bytes));
            var store = new FinishedGeometryStore(directory);
            var parts = store.Read(oldKey).GetAwaiter().GetResult();
            object[] restore = { source, parts, null };
            if (!(bool)World.GetMethod("RestorePavingCache", Hidden).Invoke(null, restore))
                throw new Exception("Saved source-exact paving fixture failed restoration; replanning forbidden");
            Set(source, "preparedPaving", restore[2]);
            var root = new GameObject("Owned 33b numeric acceptance");
            try
            {
                var world = root.AddComponent<NewbridgeWorld>();
                world.Generation33bEnabled = optimise;
                world.GenerationCapture = level == GenerationDiagnosticLevel.Off ? GenerationDiagnostics.Disabled : new GenerationDiagnostics(level);
                foreach (string name in new[] { "PreparedRoadClearanceEnabled", "ReuseFittedHeightQueriesEnabled", "ReuseTerrainNeighbourQueriesEnabled", "ReuseJunctionSourceQueriesEnabled", "SkipEmptyTunnelProbesEnabled" })
                    World.GetProperty(name, Hidden).SetValue(world, true);
                ((Dictionary<Vector2Int, NewbridgeWorld.Map>)Field(world, "areas")).Add(new Vector2Int(11, -8), source);
                Set(world, "map", source); Set(world, "workingMap", source); Call(world, "IndexMap", source);
                var batchType = World.GetNestedType("Batch", Hidden);
                var passes = new JArray();
                for (int pass = 0; pass < 2; pass++)
                {
                    ((IDictionary)Field(world, "portalCellFloors")).Clear(); ((IDictionary)Field(world, "pathGroundSamples")).Clear();
                    var grid = new float[33, 33]; var watch = Stopwatch.StartNew();
                    for (int z = 0; z < 33; z++) for (int x = 0; x < 33; x++)
                        grid[x, z] = (float)Call(world, "Ground", 283 * 64f + x * 2f, -172 * 64f + z * 2f);
                    double ground = watch.Elapsed.TotalMilliseconds;
                    var batch = Activator.CreateInstance(batchType, Hidden, null, new object[] { "Terrain", null, false }, null);
                    watch.Restart();
                    for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
                    {
                        float a = 283 * 64f + x * 2f, b = -172 * 64f + z * 2f;
                        Call(world, "TerrainCell", batch, new Vector3(a, grid[x,z], b), new Vector3(a, grid[x,z+1], b+2),
                            new Vector3(a+2,grid[x+1,z+1],b+2), new Vector3(a+2,grid[x+1,z],b));
                    }
                    passes.Add(new JObject { ["pass"] = pass, ["groundMs"] = ground, ["terrainCellMs"] = watch.Elapsed.TotalMilliseconds,
                        ["heightHash"] = GeometryHash(batch, grid, true), ["geometryHash"] = GeometryHash(batch, grid),
                        ["vertices"] = (int)batchType.GetProperty("VertexCount", Hidden).GetValue(batch) });
                }
                return new JObject { ["optimised"] = optimise, ["diagnostics"] = level.ToString(), ["sourceExactPavingRestored"] = true, ["passes"] = passes };
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static void Batch()
        {
            try
            {
                Require(new PlayerProfile().generation33bDiagnostics == 0, "diagnostics default Off");
                string previousStorage=PlayerProfile.StorageOverride;
                try
                {
                    PlayerProfile.StorageOverride=Root+"/Evidence/profile-migration-fixture.json";
                    var oldProfile=JObject.Parse(JsonUtility.ToJson(new PlayerProfile()));
                    oldProfile.Remove("generation33b");oldProfile.Remove("generation33bDiagnostics");
                    File.WriteAllText(PlayerProfile.StorageOverride,oldProfile.ToString());
                    var migrated=PlayerProfile.Load();
                    Require(!migrated.LoadBlocked&&migrated.generation33b&&migrated.generation33bDiagnostics==0,"old profile enables 33b with diagnostics Off");
                    oldProfile["generation33b"]=false;oldProfile["generation33bDiagnostics"]=2;
                    File.WriteAllText(PlayerProfile.StorageOverride,oldProfile.ToString());
                    migrated=PlayerProfile.Load();
                    Require(!migrated.LoadBlocked&&!migrated.generation33b&&migrated.generation33bDiagnostics==2,"explicit saved switches survive reload");
                }
                finally{PlayerProfile.StorageOverride=previousStorage;}
                Require(!new PlayerProfile().smoothJunctionFlares && !new PlayerProfile().osMapBuildings, "realtime detail defaults Off");
                Require(Generation33bSettings.ResolveLevel(0, new[] { Generation33bSettings.DiagnosticFlag, "detailed" }) == GenerationDiagnosticLevel.Detailed, "CLI diagnostic switch");
                Require(Generation33bSettings.ResolveLevel(2, new[] { Generation33bSettings.DiagnosticFlag, "off" }) == GenerationDiagnosticLevel.Off, "CLI Off override");
                ProfileChecks();CoroutineChecks();GroundMemoChecks();
                var cases = JObject.Parse(File.ReadAllText(Root + "/Evidence/cache-cases.json"));
                var package = new EwcPackageReader(EwcSignatureVerifier.Verify).ReadDirectory((string)cases["cases"][0]["path"]);
                var meshes = new List<Mesh>(); GameObject preview = null;
                try
                {
                    preview = OfflineCache33bPreview.CreateGeometry(package, meshes, out var extent);
                    Require(preview.GetComponentsInChildren<MeshFilter>().Length == 9, "actual nine cached meshes published");
                    Require(preview.GetComponentsInChildren<Collider>().Length == 0, "nonphysical cache cannot publish colliders");
                    Require(meshes.Sum(mesh => mesh.vertexCount) == package.Surfaces.Sum(surface => surface.Positions.Count / 3), "cached vertices used directly");
                    Require(extent.x > 0 && extent.z > 0, "native frame converted relative to local preview origin");
                }
                finally
                {
                    if (preview) UnityEngine.Object.DestroyImmediate(preview);
                    foreach (var mesh in meshes) UnityEngine.Object.DestroyImmediate(mesh);
                }
                var baseline = Numeric(false, GenerationDiagnosticLevel.Off);
                var optimised = Numeric(true, GenerationDiagnosticLevel.Off);
                var detailed = Numeric(true, GenerationDiagnosticLevel.Detailed);
                string expected = (string)baseline["passes"][0]["geometryHash"];
                foreach (var run in new[] { baseline, optimised, detailed })
                    foreach (var pass in (JArray)run["passes"])
                        Require((string)pass["geometryHash"] == expected, "saved terrain vertices/indices/heights equal: " + run["optimised"] + "/" + run["diagnostics"] + "/" + pass["pass"]);
                var report = new JObject { ["status"] = "passed", ["checks"] = new JArray(checks), ["numeric"] = new JArray(baseline, optimised, detailed),
                    ["scope"] = "Actual private source/paving terrain replay and Unity mesh publication; no route timing, physical EWC admission or full 33b qualification" };
                var identity=JObject.Parse(File.ReadAllText(Root+"/Source/SOURCE_IDENTITY.json"));
                report["runtimeSource"]=identity["sharedSource"];
                report["geometryIdentity"]=identity["geometryIdentity"];
                report["runtimeAssemblySha256"]=Hash(File.ReadAllBytes(World.Assembly.Location));
                report["generationCoreAssemblySha256"]=Hash(File.ReadAllBytes(typeof(GenerationDiagnostics).Assembly.Location));
                File.WriteAllText(Root + "/Evidence/unity-checks"+AttemptSuffix+".json", report.ToString());
                UnityEngine.Debug.Log("ENGINE33B FOCUSED CHECKS PASSED " + checks.Count);
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
                File.WriteAllText(Root + "/Evidence/unity-checks-failure"+AttemptSuffix+".txt", error.ToString());
                EditorApplication.Exit(1);
            }
        }
    }
}
