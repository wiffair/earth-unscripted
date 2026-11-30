using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;

namespace EarthUnscripted.Editor
{
    // Captured input regression for the unchanged production clearance helper.
    // It does not reconstruct generator-time refs, source flags or cooked PhysX IDs.
    public static class BristolTerrainContactVerification
    {
        [Serializable] public sealed class CapturedVector
        {
            public int xBits, yBits, zBits;
            public double[] exactBinary32;
            static float Decode(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
            public Vector3 Value => new Vector3(Decode(xBits), Decode(yBits), Decode(zBits));
        }
        [Serializable] public sealed class CapturedTriangle
        {
            public int meshIndex, exportArrayIndex, submesh, triangleInSubmesh, rawFlattenedTriangleOrdinal;
            public int[] rawVertexIndicesWithBaseVertex;
            public CapturedVector[] vertices;
        }
        [Serializable] public sealed class CapturedFixture
        {
            public string schema;
            public CapturedTriangle[] fans, roads;
            public CapturedVector highVertex;
            public CapturedVector[] contacts;
        }
        static bool Same(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        static bool Contains(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices, Vector3 point)
        { for (int i = 0; i < indices.Count; i++) if (Same(vertices[indices[i]], point)) return true; return false; }
        // Independent double interpolation over the exact float output: no edge
        // epsilon, widened road footprint or changed production clipping threshold.
        static double Sample(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> indices, double x, double z)
        {
            double best = double.NegativeInfinity;
            for (int i = 0; i + 2 < indices.Count; i += 3)
            {
                Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                double ax = a.x, az = a.z, bx = b.x, bz = b.z, cx = c.x, cz = c.z;
                double denominator = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                if (denominator == 0) continue;
                double u = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / denominator;
                double v = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / denominator;
                if (u < 0 || v < 0 || u + v > 1) continue;
                best = Math.Max(best, a.y * u + b.y * v + c.y * (1 - u - v));
            }
            return best;
        }
        static List<Vector3> Vertices(CapturedTriangle triangle)
        { var result = new List<Vector3>(); foreach (var v in triangle.vertices) result.Add(v.Value); return result; }
        public static void Batch()
        { try { Run(); UnityEditor.EditorApplication.Exit(0); } catch (Exception error) { Debug.LogException(error); UnityEditor.EditorApplication.Exit(1); } }
        public static void Run()
        {
            string path = Path.Combine(Application.dataPath, "EarthUnscripted/Editor/Fixtures/BristolTerrainSeamContact.json");
            var fixture = JsonUtility.FromJson<CapturedFixture>(File.ReadAllText(path));
            int checks = 0;
            void Check(bool ok, string label) { if (!ok) throw new Exception("Bristol captured seam: " + label); checks++; }
            Check(fixture.schema == "bristol-terrain-seam-contact-v1" && fixture.fans.Length == 2 && fixture.roads.Length == 2 && fixture.contacts.Length == 2, "fixture scope");
            Check(fixture.fans[0].triangleInSubmesh == 28 && fixture.fans[1].triangleInSubmesh == 41 && fixture.roads[0].triangleInSubmesh == 2018 && fixture.roads[1].triangleInSubmesh == 6859, "raw triangle provenance");
            foreach (var triangle in new[] { fixture.fans[0], fixture.fans[1], fixture.roads[0], fixture.roads[1] })
            {
                Check(triangle.vertices.Length == 3 && triangle.rawVertexIndicesWithBaseVertex.Length == 3, "raw triangle shape");
                foreach (var encoded in triangle.vertices)
                {
                    Vector3 v = encoded.Value;
                    Check((double)v.x == encoded.exactBinary32[0] && (double)v.y == encoded.exactBinary32[1] && (double)v.z == encoded.exactBinary32[2], "authoritative binary32 coordinates");
                }
            }
            var own = Vertices(fixture.roads[0]); var south = Vertices(fixture.roads[1]);
            int shared = 0; foreach (var a in own) foreach (var b in south) if (Same(a, b)) shared++;
            Check(shared == 2, "actual asphalt triangles share an exact finite cap edge");
            var high = fixture.highVertex.Value;
            Check(Sample(own, new[] { 0, 1, 2 }, high.x, high.z) < high.y - 1, "high V is above actual own finite asphalt in exact-double interpolation");
            foreach (bool ground in new[] { false, true }) foreach (var fan in fixture.fans)
            {
                var terrain = Vertices(fan); var input = new[] { 0, 1, 2 };
                var ownResult = NewbridgeWorld.ConstrainTerrainPavement(terrain, input, own, new[] { new NewbridgeWorld.PavementTriangleRef(0, ground) });
                Check(ownResult.changedTriangles == 0 && ownResult.addedVertices.Count == 0 && ownResult.indices.Count == 3, "own-only canonical float clipping retains fan " + fan.triangleInSubmesh);
                Check(ownResult.indices[0] == 0 && ownResult.indices[1] == 1 && ownResult.indices[2] == 2 && Contains(terrain, ownResult.indices, high), "own-only retains exact high V and original indices");
                foreach (bool reverse in new[] { false, true })
                {
                    var roads = new List<Vector3>(); roads.AddRange(reverse ? south : own); roads.AddRange(reverse ? own : south);
                    var refs = new[] { new NewbridgeWorld.PavementTriangleRef(0, ground), new NewbridgeWorld.PavementTriangleRef(3, ground) };
                    var result = NewbridgeWorld.ConstrainTerrainPavement(terrain, input, roads, refs);
                    var all = new List<Vector3>(terrain); all.AddRange(result.addedVertices);
                    Check(result.changedTriangles == 1 && result.indices.Count > 3, "authorized lower neighbor splits captured fan in either input order");
                    Check(!Contains(all, result.indices, high), "intrusive high V is absent from referenced output");
                    double deckAtV = Sample(own, input, high.x, high.z), afterV = Sample(all, result.indices, high.x, high.z);
                    Check(!double.IsInfinity(afterV) && afterV <= deckAtV - .10, "high V neighborhood retains soil below lower asphalt");
                    Check(Contains(all, result.indices, terrain[fan.triangleInSubmesh == 28 ? 1 : 0]), "known outside low corner remains exactly unchanged");
                    if (fan.triangleInSubmesh == 28)
                        Check(Contains(all, result.indices, terrain[2]), "second known outside low corner remains exactly unchanged");
                    if (fan.triangleInSubmesh == 41) foreach (var contact in fixture.contacts)
                    {
                        Vector3 p = contact.Value; int covered = 0;
                        // A 3x3 neighborhood at two world-coordinate float ULPs.
                        // Only strict original-fan and actual finite-road coverage grants a probe.
                        for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++)
                        {
                            double x = (double)p.x + dx / 512.0, z = (double)p.z + dz / 512.0;
                            double before = Sample(terrain, input, x, z), deck = Sample(south, input, x, z);
                            if (double.IsInfinity(before) || double.IsInfinity(deck)) continue;
                            double after = Sample(all, result.indices, x, z);
                            Check(before > deck + 1 && !double.IsInfinity(after) && after <= deck - .10, "captured contact neighborhood intrusion is removed with coverage"); covered++;
                        }
                        Check(covered >= 6, "contact neighborhood has multiple finite covered probes");
                        double atContact = Sample(all, result.indices, p.x, p.z);
                        Check(!double.IsInfinity(atContact) && p.y - atContact > 1, "captured manifold point is separated from replayed terrain");
                    }
                }
            }
            Debug.Log("BRISTOL TERRAIN CONTACT PASS checks=" + checks + " capturedFans=28,41 actualLowerRoads=2018,6859 ground=false,true order=forward,reverse; numeric input regression only");
        }
    }
}
