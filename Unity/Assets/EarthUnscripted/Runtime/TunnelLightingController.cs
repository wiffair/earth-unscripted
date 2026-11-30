using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
namespace EarthUnscripted
{
    // Fittings are instanced, with no colliders and no shadow maps. A small,
    // reused pool illuminates only the nearby same-height bore, day or night.
    public sealed class TunnelLightingController:MonoBehaviour
    {
        public GameSession Session;
        public int FixtureCount=>layout?.Count??0;
        public int ActiveLights {get;private set;}
        public bool IsCarInsideLitBore=>Session&&Session.Car&&IsInsideLitBore(Session.Car.Body.position);
        public bool IsInsideLitBore(Vector3 position)=>TryLitBoreIdentity(position,out _,out _);
        public bool IsInsideSameLitBore(Vector3 a,Vector3 b)=>
            TryLitBoreIdentity(a,out string componentA,out int layerA)&&
            TryLitBoreIdentity(b,out string componentB,out int layerB)&&componentA==componentB&&layerA==layerB;
        public bool TryLitBoreIdentity(Vector3 position,out string component,out int layer)
        {
            component=null;layer=0;
            var world=Session?.World;var automatic=world?.AutomaticWorld;var renderer=automatic?.Renderer;
            return (Session?.Profile==null||Session.Profile.tunnelLighting)&&isActiveAndEnabled&&renderer&&layout!=null&&owner==world.Route.Region&&revision==automatic.QueryRevision&&renderer.HasGeometryAt(position)&&
                (Session.Conditions?.Shelter?.Index?.Probe(position).Covered??false)&&layout.TryLitBoreIdentity(position,out component,out layer);
        }
        public const int MaximumLights=20,MaximumVisible=512;
        TunnelLightingLayout layout;Task<TunnelLightingLayout> building;int revision=-1,requestedRevision;GeoRegion owner,requestedOwner;
        readonly List<TunnelLightingLayout.Fixture> nearby=new List<TunnelLightingLayout.Fixture>(MaximumVisible);
        readonly Matrix4x4[] matrices=new Matrix4x4[MaximumVisible];readonly Light[] pool=new Light[MaximumLights];
        Mesh cube;Material fitting;float nextSelection,retryAt;bool dirty;
        public static void ConfigureLight(Light light)
        {
            light.type=LightType.Spot;light.range=20;light.spotAngle=155;light.innerSpotAngle=110;
            light.color=new Color(1,.91f,.76f);light.shadows=LightShadows.None;light.renderMode=LightRenderMode.ForcePixel;
            light.lightUnit=UnityEngine.Rendering.LightUnit.Candela;light.intensity=1100;
        }
        void Update()
        {
            if(Session?.Profile!=null&&!Session.Profile.tunnelLighting){DisableLights();nearby.Clear();dirty=true;return;}
            var renderer=Session?.World?.AutomaticWorld?.Renderer;if(!renderer||!Session.Car)return;
            var region=Session.World.Route.Region;int version=Session.World.AutomaticWorld.QueryRevision;
            if(building!=null&&building.IsCompleted)
            {
                if(building.IsFaulted){retryAt=Time.unscaledTime+10;Debug.LogWarning("Tunnel light layout unavailable: "+building.Exception.GetBaseException().Message);}
                else if(requestedOwner==region){layout=building.Result;owner=region;revision=requestedRevision;dirty=true;}
                building=null;
            }
            if(building==null&&Time.unscaledTime>=retryAt&&(owner!=region||revision!=version))
            {
                requestedOwner=region;requestedRevision=version;var maps=renderer.ResidentAreas.ToArray();
                building=Task.Run(()=>new TunnelLightingLayout(maps));
            }
            if(owner!=region){nearby.Clear();DisableLights();return;}
            var position=Session.Car.Body.position;
            if(dirty||Time.unscaledTime>=nextSelection)
            {
                nextSelection=Time.unscaledTime+.25f;dirty=false;
                layout.Nearby(position,650,nearby,MaximumVisible);
                for(int i=nearby.Count-1;i>=0;i--)if(!renderer.HasGeometryAt(nearby[i].position))nearby.RemoveAt(i);
                if(nearby.Count>0)EnsureAssets();
                for(int i=0;i<nearby.Count;i++)matrices[i]=Matrix4x4.TRS(nearby[i].position,Quaternion.LookRotation(nearby[i].forward),new Vector3(.22f,.10f,1.2f));
            }
            // Turning daylight off is not a prerequisite for tunnel lighting.
            bool inside=Session.Conditions?.Shelter?.Index?.Probe(position).Covered??false;
            int budget=Session.Profile==null?12:Session.Profile.quality==0?8:Session.Profile.quality==1?12:Session.Profile.quality==2?16:20;
            int active=0;
            if(inside)foreach(var fixture in nearby)
            {
                if(active>=budget)break;
                if(position.y<fixture.floor-.7f||position.y>fixture.roof+.1f||(fixture.position-position).sqrMagnitude>85*85)continue;
                var light=pool[active];if(!light)
                {
                    var go=new GameObject("Nearby tunnel light");go.transform.SetParent(transform,false);light=pool[active]=go.AddComponent<Light>();
                    if(GameGraphics.HighDefinition)go.AddComponent<HDAdditionalLightData>();ConfigureLight(light);
                }
                light.transform.SetPositionAndRotation(fixture.position-Vector3.up*.12f,Quaternion.LookRotation(Vector3.down,fixture.forward));light.enabled=true;active++;
            }
            for(int i=active;i<pool.Length;i++)if(pool[i])pool[i].enabled=false;ActiveLights=active;
        }
        void LateUpdate()
        {
            if((Session?.Profile!=null&&!Session.Profile.tunnelLighting)||!cube||!fitting||nearby.Count==0)return;
            Graphics.DrawMeshInstanced(cube,0,fitting,matrices,nearby.Count,null,ShadowCastingMode.Off,false,gameObject.layer,null,LightProbeUsage.Off);
        }
        void EnsureAssets()
        {
            if(cube)return;
            var primitive=GameObject.CreatePrimitive(PrimitiveType.Cube);cube=primitive.GetComponent<MeshFilter>().sharedMesh;primitive.SetActive(false);Destroy(primitive);
            fitting=new Material(Geometry.Material("Tunnel light fitting",new Color(.95f,.91f,.8f),.15f,.5f));fitting.enableInstancing=true;
            if(fitting.HasProperty("_EmissiveColor"))fitting.SetColor("_EmissiveColor",new Color(1,.91f,.76f)*3000);
            else {fitting.EnableKeyword("_EMISSION");fitting.SetColor("_EmissionColor",new Color(1,.91f,.76f)*3);}
        }
        void DisableLights(){foreach(var light in pool)if(light)light.enabled=false;ActiveLights=0;}
        void OnDisable(){DisableLights();nearby.Clear();dirty=true;}
        void OnDestroy(){if(fitting)Destroy(fitting);}
    }
}
