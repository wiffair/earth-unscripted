using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class GeoRegion
    {
        // Derived query index only. The existing spatial indexes already require
        // points to remain immutable between RebuildRenderQueryIndexesOnly calls.
        // Keep road identity and its exact array witness; never key by road ID.
        sealed class NativeHeightIndex
        {
            internal readonly Vector3[] Points;
            internal readonly HeightRange[] Ranges;
            internal readonly bool Safe;
            internal NativeHeightIndex(Vector3[] points)
            {
                Points=points;
                if(points.Length<33){Ranges=Array.Empty<HeightRange>();return;}
                foreach(var p in points)if(!HeightIndexCoordinate(p.x)||!HeightIndexCoordinate(p.y)||!HeightIndexCoordinate(p.z)){Ranges=Array.Empty<HeightRange>();return;}
                var ranges=new System.Collections.Generic.List<HeightRange>();
                Build(1,points.Length,ranges);Ranges=ranges.ToArray();Safe=true;
            }
            int Build(int begin,int end,System.Collections.Generic.List<HeightRange> result)
            {
                int at=result.Count;result.Add(default);var range=new HeightRange{Begin=begin,End=end,Left=-1,Right=-1,MinX=float.PositiveInfinity,MinZ=float.PositiveInfinity,MaxX=float.NegativeInfinity,MaxZ=float.NegativeInfinity};
                if(end-begin>16)
                {
                    int mid=begin+(end-begin)/2;range.Left=Build(begin,mid,result);range.Right=Build(mid,end,result);var a=result[range.Left];var b=result[range.Right];range.MinX=Mathf.Min(a.MinX,b.MinX);range.MaxX=Mathf.Max(a.MaxX,b.MaxX);range.MinZ=Mathf.Min(a.MinZ,b.MinZ);range.MaxZ=Mathf.Max(a.MaxZ,b.MaxZ);
                }
                else for(int i=begin;i<end;i++)
                {
                    var a=Points[i-1];var delta=Points[i]-a;
                    // Contains every rounded a+delta*t for 0<=t<=1, including
                    // cases where a+(b-a) differs from b by an ulp.
                    float bx=a.x+delta.x,bz=a.z+delta.z;
                    range.MinX=Mathf.Min(range.MinX,Mathf.Min(a.x,bx));range.MaxX=Mathf.Max(range.MaxX,Mathf.Max(a.x,bx));range.MinZ=Mathf.Min(range.MinZ,Mathf.Min(a.z,bz));range.MaxZ=Mathf.Max(range.MaxZ,Mathf.Max(a.z,bz));
                }
                result[at]=range;return at;
            }
            // Search the nearer bounding box first. Source-order traversal can
            // visit almost every segment when a vehicle is near the far end of
            // a long bridge. The winning source index preserves the original
            // first-segment tie rule even when traversal order changes.
            static float LowerDistanceSquared(HeightRange range, float x, float z)
            {
                float dx = x < range.MinX ? range.MinX - x : x > range.MaxX ? x - range.MaxX : 0;
                float dz = z < range.MinZ ? range.MinZ - z : z > range.MaxZ ? z - range.MaxZ : 0;
                return dx * dx + dz * dz;
            }

            internal void Query(int index, float x, float z, ref float best,
                ref float height, ref int bestSegment)
            {
                var range = Ranges[index];
                float lower = LowerDistanceSquared(range, x, z);
                // An equal-distance box may still contain an EARLIER segment.
                // Never discard it solely because a later segment won first.
                if (lower > best || lower == best && range.Begin >= bestSegment) return;
                if (range.Left >= 0)
                {
                    int first = range.Left, second = range.Right;
                    if (LowerDistanceSquared(Ranges[second], x, z) <
                        LowerDistanceSquared(Ranges[first], x, z))
                    {
                        first = range.Right;
                        second = range.Left;
                    }
                    Query(first, x, z, ref best, ref height, ref bestSegment);
                    Query(second, x, z, ref best, ref height, ref bestSegment);
                    return;
                }
                for (int i = range.Begin; i < range.End; i++)
                {
                    // Keep the original float operations and interpolation.
                    var a = Points[i - 1]; var delta = Points[i] - a;
                    float lengthSquared = delta.x * delta.x + delta.z * delta.z;
                    if (lengthSquared < .000001f) continue;
                    float t = Mathf.Clamp01(((x - a.x) * delta.x + (z - a.z) * delta.z) / lengthSquared);
                    var point = a + delta * t;
                    float squared = (x - point.x) * (x - point.x) + (z - point.z) * (z - point.z);
                    if (squared > best || squared == best && i >= bestSegment) continue;
                    best = squared; height = point.y; bestSegment = i;
                }
            }

        }
        struct HeightRange {internal int Begin,End,Left,Right;internal float MinX,MaxX,MinZ,MaxZ;}
        static readonly ConditionalWeakTable<GeoRoad,NativeHeightIndex> nativeHeightIndices=new ConditionalWeakTable<GeoRoad,NativeHeightIndex>();
        static readonly object nativeHeightIndexGate=new object();
        static bool HeightIndexCoordinate(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value)&&Mathf.Abs(value)<=1e12f;
        static void PrepareNativeHeightIndex(GeoRoad road)
        {
            var points=road.points;var prepared=new NativeHeightIndex(points);
            lock(nativeHeightIndexGate){if(!ReferenceEquals(points,road.points))return;nativeHeightIndices.Remove(road);nativeHeightIndices.Add(road,prepared);}
        }
        static float NativeProfileHeight(GeoRoad road, float x, float z)
        {
            if(road!=null&&road.points!=null&&HeightIndexCoordinate(x)&&HeightIndexCoordinate(z)&&nativeHeightIndices.TryGetValue(road,out var index)&&index.Safe&&ReferenceEquals(index.Points,road.points))
            {float best=float.PositiveInfinity,height=road.points[0].y;int segment=int.MaxValue;index.Query(0,x,z,ref best,ref height,ref segment);return height;}
            float originalBest = float.PositiveInfinity, originalHeight = road.points[0].y;
            for (int i = 1; i < road.points.Length; i++)
            {
                var a = road.points[i - 1]; var delta = road.points[i] - a;
                float lengthSquared = delta.x * delta.x + delta.z * delta.z;
                if (lengthSquared < .000001f) continue;
                float t = Mathf.Clamp01(((x - a.x) * delta.x + (z - a.z) * delta.z) / lengthSquared);
                var point = a + delta * t;
                float squared = (x - point.x) * (x - point.x) + (z - point.z) * (z - point.z);
                if (squared >= originalBest) continue;
                originalBest = squared; originalHeight = point.y;
            }
            return originalHeight;
        }
    }
}
