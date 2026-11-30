using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        [Serializable] public sealed class StreetLight
        {public string id,heightSource,positionSource,lightSource;public float x,y,z,height,dx,dz;public Vector3 Position=>new Vector3(x,y,z);}
        IEnumerator MappedStreetLightLoop()
        {
            var root=new GameObject("Owned mapped street lights");root.transform.SetParent(transform,false);ownedRoots.Add(root);
            root.AddComponent<MappedStreetLightPresentation>().Initialize(this);yield break;
        }
    }
    // No colliders, no shadow maps, fixed instance/light budgets, owned per-world lifetime.
    public sealed class MappedStreetLightPresentation:MonoBehaviour
    {
        public const int MaximumVisible=192,MaximumLights=12;
        NewbridgeWorld world;EarthUnscripted.GameSession session;
        readonly List<NewbridgeWorld.StreetLight> nearby=new List<NewbridgeWorld.StreetLight>();
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
        readonly Matrix4x4[] posts=new Matrix4x4[MaximumVisible],arms=new Matrix4x4[MaximumVisible],heads=new Matrix4x4[MaximumVisible];
        readonly Light[] pool=new Light[MaximumLights];
        Mesh cube;Material postMaterial,headMaterial;float nextSelection;bool previousProps,previousLighting;int count;
        public int VisibleFixtures=>count;public int ActiveLights {get;private set;}
        public void Initialize(NewbridgeWorld owner){world=owner;session=FindFirstObjectByType<EarthUnscripted.GameSession>();}
        public static bool Night(float daylight)=>daylight<.3f;
        static bool Props(EarthUnscripted.PlayerProfile p)=>p==null||p.streetLampProps;
        static bool Lighting(EarthUnscripted.PlayerProfile p)=>p==null||p.streetLighting;
        public static void ConfigureLight(Light light)
        {light.type=LightType.Spot;light.range=22;light.spotAngle=120;light.innerSpotAngle=85;light.shadows=LightShadows.None;light.color=new Color(1,.89f,.7f);light.lightUnit=UnityEngine.Rendering.LightUnit.Candela;light.intensity=950;}
        void EnsureAssets()
        {
            if(cube)return;var primitive=GameObject.CreatePrimitive(PrimitiveType.Cube);cube=primitive.GetComponent<MeshFilter>().sharedMesh;primitive.SetActive(false);if(Application.isPlaying)Destroy(primitive);else DestroyImmediate(primitive);
            postMaterial=new Material(EarthUnscripted.Geometry.Material("Mapped street lamp metal",new Color(.19f,.21f,.22f),.55f,.25f));postMaterial.enableInstancing=true;
            headMaterial=new Material(EarthUnscripted.Geometry.Material("Mapped street lamp fitting",new Color(.92f,.87f,.72f),.1f,.35f));headMaterial.enableInstancing=true;
        }
        void Select(Vector3 position,bool props,bool lighting)
        {
            nearby.Clear();seen.Clear();
            var order=Comparer<NewbridgeWorld.StreetLight>.Create((a,b)=>(a.Position-position).sqrMagnitude.CompareTo((b.Position-position).sqrMagnitude));
            foreach(var map in world.ResidentAreas)
            foreach(var lamp in map.streetLights??Array.Empty<NewbridgeWorld.StreetLight>())
            {
                if(lamp==null||string.IsNullOrEmpty(lamp.id)||!seen.Add(lamp.id)||(lamp.Position-position).sqrMagnitude>450*450||!world.HasGeometryAt(lamp.Position))continue;
                // Retain only the nearest bounded cohort even in a dense area.
                int at=nearby.BinarySearch(lamp,order);
                if(at<0)at=~at;if(at>=MaximumVisible)continue;nearby.Insert(at,lamp);if(nearby.Count>MaximumVisible)nearby.RemoveAt(MaximumVisible);
            }
            count=props?nearby.Count:0;
            if(count>0)EnsureAssets();
            for(int i=0;i<count;i++)
            {
                var lamp=nearby[i];var p=lamp.Position;float h=Mathf.Clamp(lamp.height,2,18);var forward=new Vector3(lamp.dx,0,lamp.dz);if(forward.sqrMagnitude<.01f)forward=Vector3.forward;var q=Quaternion.LookRotation(forward);
                posts[i]=Matrix4x4.TRS(p+Vector3.up*(h*.5f),q,new Vector3(.11f,h,.11f));
                arms[i]=Matrix4x4.TRS(p+Vector3.up*(h-.1f)+forward*.45f,q,new Vector3(.09f,.09f,.9f));
                heads[i]=Matrix4x4.TRS(p+Vector3.up*(h-.17f)+forward*.85f,q,new Vector3(.32f,.12f,.55f));
            }
        }
        void Update()
        {
            if(!world)return;if(!session)session=FindFirstObjectByType<EarthUnscripted.GameSession>();if(!session||!session.Car)return;
            var profile=session.Profile;bool props=Props(profile),lighting=Lighting(profile);var position=session.Car.Body.position;
            if(!props&&!lighting){count=0;nearby.Clear();DisableLights();previousProps=false;previousLighting=false;return;}
            if(Time.unscaledTime>=nextSelection||props!=previousProps||lighting!=previousLighting)
            {nextSelection=Time.unscaledTime+.5f;Select(position,props,lighting);previousProps=props;previousLighting=lighting;}
            bool night=lighting&&Night(session.Conditions?session.Conditions.Daylight:1);int active=0;
            if(night)foreach(var lamp in nearby)
            {
                if(active>=MaximumLights)break;if((lamp.Position-position).sqrMagnitude>100*100||Mathf.Abs(lamp.y-position.y)>15)continue;
                var light=pool[active];if(!light)
                {var go=new GameObject("Nearby mapped street light");go.transform.SetParent(transform,false);light=pool[active]=go.AddComponent<Light>();if(EarthUnscripted.GameGraphics.HighDefinition)go.AddComponent<HDAdditionalLightData>();ConfigureLight(light);}
                var forward=new Vector3(lamp.dx,0,lamp.dz);light.transform.SetPositionAndRotation(lamp.Position+Vector3.up*(Mathf.Clamp(lamp.height,2,18)-.22f)+forward*.85f,Quaternion.LookRotation(Vector3.down,forward.sqrMagnitude>.01f?forward:Vector3.forward));light.enabled=true;active++;
            }
            for(int i=active;i<pool.Length;i++)if(pool[i])pool[i].enabled=false;ActiveLights=active;
            if(headMaterial)
            {
                var warm=new Color(1,.89f,.7f);
                if(headMaterial.HasProperty("_EmissiveColor"))headMaterial.SetColor("_EmissiveColor",warm*(night?1600:0));
                else{headMaterial.EnableKeyword("_EMISSION");headMaterial.SetColor("_EmissionColor",warm*(night?2:0));}
            }
        }
        void LateUpdate()
        {
            if(!cube||!postMaterial||!headMaterial||count==0)return;
            Graphics.DrawMeshInstanced(cube,0,postMaterial,posts,count,null,ShadowCastingMode.Off,false,gameObject.layer,null,LightProbeUsage.Off);
            Graphics.DrawMeshInstanced(cube,0,postMaterial,arms,count,null,ShadowCastingMode.Off,false,gameObject.layer,null,LightProbeUsage.Off);
            Graphics.DrawMeshInstanced(cube,0,headMaterial,heads,count,null,ShadowCastingMode.Off,false,gameObject.layer,null,LightProbeUsage.Off);
        }
        void DisableLights(){foreach(var light in pool)if(light)light.enabled=false;ActiveLights=0;}
        void OnDisable(){DisableLights();count=0;nextSelection=0;}
        void OnDestroy(){DisableLights();if(postMaterial){if(Application.isPlaying)Destroy(postMaterial);else DestroyImmediate(postMaterial);}if(headMaterial){if(Application.isPlaying)Destroy(headMaterial);else DestroyImmediate(headMaterial);}}
    }
}
