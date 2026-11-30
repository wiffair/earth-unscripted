using System;
using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted
{
    // Read-only XZ broad phase. Exact tyre/triangle tests still decide membership.
    // Twenty-metre cells keep footprint admission proportional to nearby segments.
    internal sealed class CircuitQuadLookup
    {
        const float CellMetres=20, PaddingMetres=.001f;
        readonly Dictionary<Vector2Int,List<int>> cells=new Dictionary<Vector2Int,List<int>>();
        public void Add(int id,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            float lowX=Mathf.Min(a.x,b.x,c.x,d.x),highX=Mathf.Max(a.x,b.x,c.x,d.x);
            float lowZ=Mathf.Min(a.z,b.z,c.z,d.z),highZ=Mathf.Max(a.z,b.z,c.z,d.z);
            int firstX=Cell(lowX-PaddingMetres),lastX=Cell(highX+PaddingMetres),firstZ=Cell(lowZ-PaddingMetres),lastZ=Cell(highZ+PaddingMetres);
            if(lastX-firstX>64||lastZ-firstZ>64)throw new ArgumentException("Circuit segment broad-phase capacity; unsupported geometry retained");
            for(int x=firstX;x<=lastX;x++)for(int z=firstZ;z<=lastZ;z++)
            {
                var key=new Vector2Int(x,z);if(!cells.TryGetValue(key,out var ids))cells[key]=ids=new List<int>();ids.Add(id);
            }
        }
        public IEnumerable<int> Near(Vector3 first,Vector3 second)
        {
            int lowX=Cell(Mathf.Min(first.x,second.x)-PaddingMetres),highX=Cell(Mathf.Max(first.x,second.x)+PaddingMetres);
            int lowZ=Cell(Mathf.Min(first.z,second.z)-PaddingMetres),highZ=Cell(Mathf.Max(first.z,second.z)+PaddingMetres);
            for(int x=lowX;x<=highX;x++)for(int z=lowZ;z<=highZ;z++)
                if(cells.TryGetValue(new Vector2Int(x,z),out var ids))foreach(int id in ids)yield return id;
        }
        static int Cell(float value)=>Mathf.FloorToInt(value/CellMetres);
    }
}
