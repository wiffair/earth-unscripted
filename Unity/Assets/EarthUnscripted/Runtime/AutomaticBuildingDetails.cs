using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using NativeWorld = EarthUnscripted.NewbridgePrototype.NewbridgeWorld;

namespace EarthUnscripted
{
    // Decorative openings on mapped footprints. These do not change a wall's
    // collision shape, surveyed road profiles, or any character material.
    public sealed class AutomaticBuildingDetails : MonoBehaviour
    {
        sealed class Facades
        {
            public Vector3 owner;
            public Bounds bounds;
            public readonly List<Matrix4x4> frames=new List<Matrix4x4>();
            public readonly List<Matrix4x4> glass=new List<Matrix4x4>();
        }
        AutomaticWorldHost host;
        GameSession session;
        Material frame,glass;
        Mesh quad;
        List<Facades> facades=new List<Facades>();
        sealed class AreaFacades {public NativeWorld.Building[] houses;public List<Facades> groups;}
        Dictionary<NativeWorld.Map,AreaFacades> areaFacades=new Dictionary<NativeWorld.Map,AreaFacades>();
        public int RetainedFacadeGroups {get;private set;}
        // Only retired groups may supply a build. Published matrices are never
        // cleared or written while that build yields to rendering.
        const long MaximumInactiveMatrixBytes=32L*1024*1024;
        const int MaximumInactiveGroups=2048;
        readonly List<Facades> inactiveFacades=new List<Facades>();
        long inactiveMatrixBytes;
        bool buildingDetails,shuttingDown;
        public long InactiveMatrixBytes=>inactiveMatrixBytes;
        public int InactiveGroups=>inactiveFacades.Count;
        public int ReusedFacadeGroups {get;private set;}

        static long MatrixBytes(Facades group)=>((long)group.frames.Capacity+group.glass.Capacity)*64;
        Facades TakeFacade(Vector3 owner,Bounds bounds)
        {
            Facades group;
            if(inactiveFacades.Count>0)
            {
                int index=inactiveFacades.Count-1;group=inactiveFacades[index];inactiveFacades.RemoveAt(index);
                inactiveMatrixBytes-=MatrixBytes(group);ReusedFacadeGroups++;
            }
            else group=new Facades();
            group.frames.Clear();group.glass.Clear();group.owner=owner;group.bounds=bounds;return group;
        }
        static long NeededCapacity(int count){if(count==0)return 0;long capacity=4;while(capacity<count)capacity*=2;return capacity;}
        long InactiveBudget()
        {
            long bytes=0;
            foreach(var group in facades)bytes=System.Math.Min(MaximumInactiveMatrixBytes,bytes+(NeededCapacity(group.frames.Count)+NeededCapacity(group.glass.Count))*64);
            return bytes;
        }
        void RetainInactive(Facades group,long budget,int count)
        {
            long bytes=MatrixBytes(group);group.frames.Clear();group.glass.Clear();
            if(shuttingDown||inactiveFacades.Count>=count||bytes>budget-inactiveMatrixBytes)return;
            inactiveFacades.Add(group);inactiveMatrixBytes+=bytes;
        }
        void Publish(List<Facades> next)
        {
            var previous=facades;facades=next;indexed=true;
            // Drop unclaimed older spares, then keep only one retired generation.
            // Demand uses actual counts with ordinary List growth slack, never
            // inherited Capacity: a tiny group cannot justify an old-city array.
            inactiveFacades.Clear();inactiveMatrixBytes=0;
            long budget=InactiveBudget();int count=System.Math.Min(MaximumInactiveGroups,facades.Count);
            var retained=new HashSet<Facades>(facades);
            foreach(var group in previous)if(!retained.Contains(group))RetainInactive(group,budget,count);
        }
        readonly Matrix4x4[] draw=new Matrix4x4[1023];
        readonly Plane[] planes=new Plane[6];
        bool indexed,reindexPending,reindexRunning;
        public int VisibleOpenings {get;private set;}

        public void Initialize(AutomaticWorldHost owner)
        {
            host=owner;session=FindFirstObjectByType<GameSession>();
            var art=Resources.Load<AutomaticSceneryResources>("AutomaticWorld/Scenery");
            frame=Make("Owned window frames",new Color(.64f,.66f,.6f),.22f,art.surfaceShader);
            glass=Make("Owned opaque glazing",new Color(.065f,.105f,.135f),.78f,art.surfaceShader);
            quad=new Mesh{name="Owned facade quad"};
            quad.vertices=new[]{new Vector3(-.5f,-.5f,0),new Vector3(.5f,-.5f,0),new Vector3(.5f,.5f,0),new Vector3(-.5f,.5f,0)};
            quad.normals=new[]{Vector3.forward,Vector3.forward,Vector3.forward,Vector3.forward};
            quad.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};quad.triangles=new[]{0,1,2,0,2,3};
            quad.RecalculateBounds();
            host.Renderer.AreasChanged+=Reindex;Reindex();
        }

        static Material Make(string name,Color colour,float smooth,Shader shader)
        {
            var material=GameGraphics.Create(shader, _euMaterial => { _euMaterial.name=name; _euMaterial.enableInstancing=true; });
            material.SetColor("_BaseColor",colour);material.SetFloat("_Smoothness",smooth);
            material.SetFloat("_NormalStrength",0);material.SetTexture("_BaseMap",Texture2D.whiteTexture);
            material.SetVector("_TileSize",new Vector4(2,2,0,0));return material;
        }

        bool FacadePresentationEnabled=>session?.Profile==null||session.Profile.buildingFacades;
        void Reindex()
        {
            if(!FacadePresentationEnabled){reindexPending=true;return;}
            if(indexed){reindexPending=true;return;}
            var work=BuildIndex();while(work.MoveNext()){}
        }
        IEnumerator ReindexBudgeted()
        {
            reindexPending=false;reindexRunning=true;
            try{yield return BuildIndex();}finally{reindexRunning=false;}
        }
        IEnumerator BuildIndex()
        {
            if(buildingDetails)throw new System.InvalidOperationException("Building facade preparation is already active");
            if(shuttingDown)yield break;
            buildingDetails=true;
            var nextFacades=new List<Facades>();var groups=new Dictionary<Vector2Int,Facades>();bool published=false;
            var nextAreas=new Dictionary<NativeWorld.Map,AreaFacades>();int retainedGroups=0;
            try
            {
            var slice=System.Diagnostics.Stopwatch.StartNew();
            var maps=new List<NativeWorld.Map>(host.Renderer.ResidentAreas);
            var seen=new HashSet<string>();
            foreach(var map in maps)
            {
                if(map.buildings==null)continue;
                var selected=new List<NativeWorld.Building>();
                foreach(var house in map.buildings.Where(h=>!h.underground && h.minHeight<=0 && h.layer<=0))
                {
                    while(!FacadePresentationEnabled){reindexPending=true;yield return null;}
                    if(slice.Elapsed.TotalMilliseconds>2){yield return null;slice.Restart();}
                    var centre=house.centre;
                    if(centre.x<map.coreMinX || centre.x>=map.coreMaxX || centre.z<map.coreMinZ || centre.z>=map.coreMaxZ || !seen.Add(house.id))continue;
                    if(house.points==null || house.points.Length<4 || house.height<2.7f)continue;
                    selected.Add(house);
                }
                // Resident maps are immutable. Preserve their published matrices
                // while adding a neighbour. Compare selected object identities as
                // well: reordering maps with duplicate source IDs can change which
                // map owns a facade and must rebuild the affected selection.
                if(areaFacades.TryGetValue(map,out var retained)&&selected.SequenceEqual(retained.houses))
                {nextAreas.Add(map,retained);nextFacades.AddRange(retained.groups);retainedGroups+=retained.groups.Count;continue;}
                var mapGroups=new List<Facades>();
                foreach(var house in selected)
                {
                    if(slice.Elapsed.TotalMilliseconds>2){yield return null;slice.Restart();}
                    var centre=house.centre;
                    var points=new List<Vector3>(house.points);
                    if(Vector3.Distance(points[0],points[points.Count-1])<.05f)points.RemoveAt(points.Count-1);
                    if(points.Count<3)continue;
                    float roof=0,area=0,longest=0;int doorEdge=0;
                    for(int i=0;i<points.Count;i++)
                    {
                        var a=points[i];var b=points[(i+1)%points.Count];
                        roof+=host.Renderer.TryNaturalHeight(a.x,a.z,out var ground)?ground:a.y;
                        area+=a.x*b.z-b.x*a.z;
                        float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;
                        if(length>longest){longest=length;doorEdge=i;}
                    }
                    roof=roof/points.Count+house.height;
                    if(house.heightIncludesRoof && (house.roofShape=="gabled" || house.roofShape=="pitched"))roof-=Mathf.Clamp(house.roofHeight,.5f,5);
                    var key=new Vector2Int(Mathf.FloorToInt(centre.x/64),Mathf.FloorToInt(centre.z/64));
                    var bounds=new Bounds(centre+Vector3.up*house.height*.5f,new Vector3(longest*2,house.height,longest*2));
                    if(!groups.TryGetValue(key,out var group))
                    {group=TakeFacade(centre,bounds);groups.Add(key,group);mapGroups.Add(group);}
                    else group.bounds.Encapsulate(bounds);
                    bool industrial=house.kind=="industrial" || house.kind=="warehouse" || house.kind=="shed";
                    for(int edge=0;edge<points.Count;edge++)
                    {
                        var a=points[edge];var b=points[(edge+1)%points.Count];
                        var delta=Vector3.ProjectOnPlane(b-a,Vector3.up);float length=delta.magnitude;
                        if(length<2.4f)continue;
                        var direction=delta/length;
                        var outward=Vector3.Cross(Vector3.up,direction)*(area>0?1:-1);
                        var rotation=Quaternion.LookRotation(outward);
                        int columns=Mathf.Min(24,Mathf.Max(1,Mathf.FloorToInt(length/2.8f)));
                        for(int column=0;column<columns;column++)
                        {
                            if(slice.Elapsed.TotalMilliseconds>2){yield return null;slice.Restart();}
                            float along=(column+.5f)/columns;var site=Vector3.Lerp(a,b,along);
                            float ground=host.Renderer.TryNaturalHeight(site.x,site.z,out var y)?y:site.y;
                            if(edge==doorEdge && column==columns/2)
                            {
                                var door=site+outward*.045f;door.y=ground+1.05f;
                                if(door.y+1.05f<roof-.2f)Opening(group,door,rotation,outward,industrial?2.3f:.95f,2.1f,false);
                            }
                            if(industrial)continue;
                            for(int floor=0;floor<12;floor++)
                            {
                                float height=ground+1.75f+floor*2.9f;
                                if(height+.7f>roof-.3f)break;
                                if(floor==0 && edge==doorEdge && column==columns/2)continue;
                                site.y=height;Opening(group,site+outward*.045f,rotation,outward,1.08f,1.35f,true);
                            }
                        }
                    }
                }
                var visibleGroups=mapGroups.Where(group=>group.glass.Count>0).ToList();
                nextAreas.Add(map,new AreaFacades{houses=selected.ToArray(),groups=visibleGroups});nextFacades.AddRange(visibleGroups);
            }
            Publish(nextFacades);areaFacades=nextAreas;RetainedFacadeGroups+=retainedGroups;published=true;
            }
            finally
            {
                if(!published)
                {
                    long budget=InactiveBudget();int count=System.Math.Min(MaximumInactiveGroups,facades.Count);
                    foreach(var group in groups.Values)RetainInactive(group,budget,count);
                    nextAreas.Clear();
                }
                groups.Clear();buildingDetails=false;
            }
        }

        void Opening(Facades group,Vector3 centre,Quaternion rotation,Vector3 outward,float width,float height,bool mullions)
        {
            if(!host.Renderer.FacadeOpeningClear(centre,width,height))return;
            group.frames.Add(Matrix4x4.TRS(centre,rotation,new Vector3(width+.12f,height+.12f,1)));
            group.glass.Add(Matrix4x4.TRS(centre+outward*.008f,rotation,new Vector3(width,height,1)));
            if(!mullions)return;
            group.frames.Add(Matrix4x4.TRS(centre+outward*.014f,rotation,new Vector3(.035f,height,1)));
            group.frames.Add(Matrix4x4.TRS(centre+outward*.014f,rotation,new Vector3(width,.035f,1)));
        }

        void LateUpdate()
        {
            using var diagnosticTiming=WorkTelemetry.Measure("frame.facade-draw",null,8);
            if(!FacadePresentationEnabled){VisibleOpenings=0;return;}
            if(reindexPending && !reindexRunning)StartCoroutine(ReindexBudgeted());
            VisibleOpenings=0;
            if(!host || !host.View || session?.Profile==null || session.Profile.quality==0)return;
            float range=GraphicsQualityPreset.BuildingDetailRange(session.Profile.quality);
            var view=host.View;GeometryUtility.CalculateFrustumPlanes(view,planes);
            foreach(var group in facades)
            {
                if(group.bounds.SqrDistance(view.transform.position)>range*range || !GeometryUtility.TestPlanesAABB(planes,group.bounds) || !host.Renderer.HasBuildingVisualAt(group.owner))continue;
                Draw(group.frames,frame,view);Draw(group.glass,glass,view);VisibleOpenings+=group.glass.Count;
            }
        }
        void Draw(List<Matrix4x4> matrices,Material material,Camera view)
        {
            for(int offset=0;offset<matrices.Count;offset+=1023)
            {
                int count=Mathf.Min(1023,matrices.Count-offset);matrices.CopyTo(offset,draw,0,count);
                Graphics.DrawMeshInstanced(quad,0,material,draw,count,null,ShadowCastingMode.Off,true,gameObject.layer,view);
            }
        }
        void OnDestroy()
        {
            shuttingDown=true;StopAllCoroutines();
            if(host && host.Renderer)host.Renderer.AreasChanged-=Reindex;
            facades.Clear();areaFacades.Clear();inactiveFacades.Clear();inactiveMatrixBytes=0;
            if(quad)Destroy(quad);if(frame)Destroy(frame);if(glass)Destroy(glass);
        }
    }
}
