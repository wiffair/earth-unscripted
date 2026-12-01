using System;
using System.Collections;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        [Serializable] public sealed class ParkingArea
        {
            public string id,sourceId,name,surface,surfaceSource,access,levelSource;
            public float minX,minZ,maxX,maxZ;public int layer,cellMinX,cellMinZ,cellNx,cellNz;public int[] cellTriangles;
            public Vector3[] outline,vertices;public CoastRing[] holes;
        }
        // Parking is published in the same owned asphalt mesh/collider and
        // finished-geometry transaction as its access roads, never a visual decal.
        IEnumerator AppendMappedParking(Map map,Vector2Int key,Batch roads)
        {
            if(map?.parkingAreas==null)yield break;
            float x=key.x*ChunkSize,z=key.y*ChunkSize;
            roads.ClipParkingChunk(map,x,z);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach(var area in map.parkingAreas)
                {
                    if(area==null||area.layer!=0||area.maxX<x||area.minX>x+ChunkSize||area.maxZ<z||area.minZ>z+ChunkSize)continue;
                    var provenance=new TerrainPavementProvenance(area.sourceId,0,"0",false,false,4.8f,TerrainPassageHeightPolicy.GameplayRoadClearance,TerrainPavementEdgeKind.Unknown,TerrainPavementEdgeKind.Unknown,TerrainPavementEdgeKind.Unknown,roads.TerrainSourceSlice);
                    for(int i=0;i+2<(area.vertices?.Length??0);i+=3)
                    {
                        var a=area.vertices[i];var b=area.vertices[i+1];var c=area.vertices[i+2];
                        if(Mathf.Max(a.x,b.x,c.x)<x||Mathf.Min(a.x,b.x,c.x)>x+ChunkSize||Mathf.Max(a.z,b.z,c.z)<z||Mathf.Min(a.z,b.z,c.z)>z+ChunkSize)continue;
                        int first=roads.VertexCount;
                        if(Vector3.Cross(b-a,c-a).y<0)roads.Triangle(a,c,b);else roads.Triangle(a,b,c);
                        for(int vertex=first;vertex+2<roads.VertexCount;vertex+=3)roads.MarkTerrainRoad(vertex,true,true,provenance);
                        if(watch.Elapsed.TotalMilliseconds>1.5){yield return null;watch.Restart();}
                    }
                }
            }
            finally{roads.ClipToSource(map);}
        }
        sealed partial class Batch
        {
            public void ClipParkingChunk(Map map,float x,float z)
            {
                ClipToSource(map);bool core=HasCore(map);SourceClipEnabled=true;
                clipWest=core?Mathf.Max(map.coreMinX,x):x;clipSouth=core?Mathf.Max(map.coreMinZ,z):z;
                clipEast=core?Mathf.Min(map.coreMaxX,x+ChunkSize):x+ChunkSize;clipNorth=core?Mathf.Min(map.coreMaxZ,z+ChunkSize):z+ChunkSize;
            }
        }
        bool TryMappedParkingSurface(Vector3 contact,out string surface)
        {
            surface=null;var map=AreaAt(contact.x,contact.z);
            if(map?.parkingAreas==null)return false;
            foreach(var area in map.parkingAreas)
            {
                if(area==null||contact.x<area.minX||contact.x>area.maxX||contact.z<area.minZ||contact.z>area.maxZ)continue;
                // Only rendered triangles count: islands and exclusions have no
                // tyre surface, even if inside the original source outline.
                int cellX=Mathf.FloorToInt(contact.x/4)-area.cellMinX,cellZ=Mathf.FloorToInt(contact.z/4)-area.cellMinZ;
                if(cellX<0||cellZ<0||cellX>=area.cellNx||cellZ>=area.cellNz)continue;
                int offset=(cellZ*area.cellNx+cellX)*2;if(area.cellTriangles==null||offset+1>=area.cellTriangles.Length)continue;
                int first=area.cellTriangles[offset],last=first+area.cellTriangles[offset+1];
                for(int i=first;i+2<last&&i+2<(area.vertices?.Length??0);i+=3)
                {
                    var a=area.vertices[i];var b=area.vertices[i+1];var c=area.vertices[i+2];
                    float den=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);if(Mathf.Abs(den)<.000001f)continue;
                    float u=((b.z-c.z)*(contact.x-c.x)+(c.x-b.x)*(contact.z-c.z))/den;
                    float v=((c.z-a.z)*(contact.x-c.x)+(a.x-c.x)*(contact.z-c.z))/den;
                    if(u<-.0001f||v<-.0001f||u+v>1.0001f)continue;
                    if(Mathf.Abs(u*a.y+v*b.y+(1-u-v)*c.y-contact.y)>1.5f)continue;
                    surface=area.surface;return true;
                }
            }
            return false;
        }
    }
}
