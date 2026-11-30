using System.Collections.Generic;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Fits supplementary lenses to the actual finished body in vehicle-local
    /// metres (+Z forward). Build-time triangle queries only; no scene colliders or
    /// physics changes. A 3mm skin clearance prevents z fighting without a floating box.
    /// Authored anchors supply the centre; the lens follows the surface at every vertex.</summary>
    public sealed class VehicleLampFitting
    {
        public const float LensClearance = .003f;
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<int> triangles = new List<int>();
        readonly Transform owner;
        // Build-time XY buckets bound the surface queries even on detailed packs.
        // 10cm cells are smaller than a cluster and do not affect the exact hit test.
        const float CellMetres = .10f;
        const float SurfaceTolerance = .00005f;
        const int MaximumBoundaryDepth = 5;
        readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>();
        static Vector2Int Cell(float x, float y) => new Vector2Int(Mathf.FloorToInt(x / CellMetres), Mathf.FloorToInt(y / CellMetres));

        public VehicleLampFitting(Transform owner, IEnumerable<MeshFilter> surfaces)
        {
            this.owner = owner;
            foreach (var filter in surfaces)
            {
                if (!filter || !filter.sharedMesh) continue;
                int start = vertices.Count;
                var matrix = owner.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (var vertex in filter.sharedMesh.vertices) vertices.Add(matrix.MultiplyPoint3x4(vertex));
                foreach (int index in filter.sharedMesh.triangles) triangles.Add(start + index);
            }
            for (int i = 0; i < triangles.Count; i += 3)
            {
                var a = vertices[triangles[i]]; var b = vertices[triangles[i + 1]]; var c = vertices[triangles[i + 2]];
                var min = Cell(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - SurfaceTolerance, Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - SurfaceTolerance);
                var max = Cell(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + SurfaceTolerance, Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + SurfaceTolerance);
                for (int x = min.x; x <= max.x; x++) for (int y = min.y; y <= max.y; y++)
                {
                    var key = new Vector2Int(x, y);
                    if (!cells.TryGetValue(key, out var bucket)) cells.Add(key, bucket = new List<int>());
                    bucket.Add(i);
                }
            }

        }

        /// <summary>Outermost front/rear intersection through an XY point. Restricts
        /// the query to that end of the car, so a missing nose never fits to its rear.</summary>
        public bool Surface(float x, float y, bool front, out float z)
        {
            z = front ? float.NegativeInfinity : float.PositiveInfinity;
            bool found = false;
            if (!cells.TryGetValue(Cell(x, y), out var candidates)) return false;
            foreach (int i in candidates)
            {
                var a = vertices[triangles[i]]; var b = vertices[triangles[i + 1]]; var c = vertices[triangles[i + 2]];
                float determinant = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
                if (Mathf.Abs(determinant) < .0000001f) continue;
                float u = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / determinant;
                float v = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / determinant;
                if (u < -.00001f || v < -.00001f || u + v > 1.00001f) continue;
                float hit = u * a.z + v * b.z + (1 - u - v) * c.z;
                if (front ? hit <= 0 : hit >= 0) continue;
                z = front ? Mathf.Max(z, hit) : Mathf.Min(z, hit); found = true;
            }
            return found;
        }

        /// <summary>Creates a subdivided lens following the body. If a fallback lies
        /// beyond the silhouette, searches down/inboard (at most 0.30m) for a complete
        /// mounting footprint. Never emits unsupported floating geometry.</summary>
        // Sutherland-Hodgman clipping in the vehicle-local XY plane; interpolate
        // Z on the source triangle, preserving its exact bumper/wing crease.
        static List<Vector3> Clip(List<Vector3> input, int axis, float bound, bool above)
        {
            var result = new List<Vector3>();
            if (input.Count == 0) return result;
            var previous = input[input.Count - 1]; bool previousInside = above ? previous[axis] >= bound : previous[axis] <= bound;
            foreach (var current in input)
            {
                bool inside = above ? current[axis] >= bound : current[axis] <= bound;
                if (inside != previousInside)
                {
                    float t = (bound - previous[axis]) / (current[axis] - previous[axis]);
                    result.Add(Vector3.LerpUnclamped(previous, current, t));
                }
                if (inside) result.Add(current);
                previous = current; previousInside = inside;
            }
            return result;
        }

        public GameObject Fit(string name, Vector3 centre, Vector2 size, bool front, Material material)
        {
            const int divisions = 4;
            var points = new Vector3[(divisions + 1) * (divisions + 1)];
            bool supported = false;
            for (int attempt = 0; attempt <= 15 && !supported; attempt++)
            {
                float down = attempt * .02f;
                float inward = Mathf.Min(attempt, 5) * .01f;
                supported = true;
                for (int row = 0; row <= divisions && supported; row++)
                for (int col = 0; col <= divisions; col++)
                {
                    float x = centre.x - Mathf.Sign(centre.x) * inward + (col / (float)divisions - .5f) * size.x;
                    float y = centre.y - down + (row / (float)divisions - .5f) * size.y;
                    if (!Surface(x, y, front, out float z)) { supported = false; break; }
                    points[row * (divisions + 1) + col] = new Vector3(x, y, z + (front ? LensClearance : -LensClearance));
                }
            }
            if (!supported) { Debug.LogWarning("No body mounting surface for " + name); return null; }
            // Clip the source faces to the lens footprint. A regular projected grid
            // can bridge a sharp bumper crease even when every grid vertex touches
            // the shell; retaining the source edges makes the entire face sit flush.
            float minX = points[0].x, maxX = points[divisions].x;
            float minY = points[0].y, maxY = points[divisions * (divisions + 1)].y;
            var fitted = new List<Vector3>(); var indices = new List<int>(); var uv = new List<Vector2>();
            for (int index = 0; index < triangles.Count; index += 3)
            {
                var a = vertices[triangles[index]]; var b = vertices[triangles[index + 1]]; var c = vertices[triangles[index + 2]];
                if (Mathf.Max(a.x, Mathf.Max(b.x, c.x)) < minX || Mathf.Min(a.x, Mathf.Min(b.x, c.x)) > maxX ||
                    Mathf.Max(a.y, Mathf.Max(b.y, c.y)) < minY || Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > maxY) continue;
                var polygon = new List<Vector3> { a, b, c };
                polygon = Clip(polygon, 0, minX, true); polygon = Clip(polygon, 0, maxX, false);
                polygon = Clip(polygon, 1, minY, true); polygon = Clip(polygon, 1, maxY, false);
                if (polygon.Count < 3) continue;
                var centrePoint = Vector3.zero; foreach (var point in polygon) centrePoint += point; centrePoint /= polygon.Count;
                if (!Surface(centrePoint.x, centrePoint.y, front, out float surfaceZ) || Mathf.Abs(centrePoint.z - surfaceZ) > .0005f) continue;
                float area = 0;
                for (int i = 1; i + 1 < polygon.Count; i++) area += Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]).z;
                if (Mathf.Abs(area) < .00000001f) continue;
                if ((area > 0) != front) polygon.Reverse();
                for (int i = 1; i + 1 < polygon.Count; i++) AddFace(polygon[0], polygon[i], polygon[i + 1], 0);
            }
            void AddFace(Vector3 a, Vector3 b, Vector3 c, int depth)
            {
                bool OnSurface(Vector3 point) => Surface(point.x, point.y, front, out float z) && Mathf.Abs(point.z - z) < SurfaceTolerance;
                bool atA = OnSurface(a), atB = OnSurface(b), atC = OnSurface(c), atCentre = OnSurface((a + b + c) / 3);
                if (atA && atB && atC && atCentre)
                {
                    int start = fitted.Count;
                    foreach (var point in new[] { a, b, c })
                    {
                        fitted.Add(point + Vector3.forward * (front ? LensClearance : -LensClearance));
                        uv.Add(new Vector2((point.x - minX) / size.x, (point.y - minY) / size.y));
                    }
                    indices.AddRange(new[] { start, start + 1, start + 2 }); return;
                }
                // Packs can contain overlapping skins. Subdivide only their visible
                // boundary, dropping covered fragments instead of bridging the gap.
                if (depth >= MaximumBoundaryDepth || !(atA || atB || atC || atCentre)) return;
                var ab = (a + b) * .5f; var bc = (b + c) * .5f; var ca = (c + a) * .5f;
                AddFace(a, ab, ca, depth + 1); AddFace(ab, b, bc, depth + 1);
                AddFace(ca, bc, c, depth + 1); AddFace(ab, bc, ca, depth + 1);
            }
            if (indices.Count == 0) { Debug.LogWarning("No exterior lens faces for " + name); return null; }
            var lamp = Geometry.Mesh("Vehicle lamp " + name, owner, fitted.ToArray(), indices.ToArray(), uv.ToArray(), material, false);
            // Lights do not cast rectangular shadows onto their own painted panels.
            lamp.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return lamp;
        }
    }
}
