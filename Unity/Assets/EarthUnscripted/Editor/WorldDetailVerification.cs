using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using Newtonsoft.Json.Linq;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    public static class WorldDetailVerification
    {
        static int checks;
        static void Check(bool v,string name){if(!v)throw new Exception("World detail: "+name);checks++;}
        public static void Batch()
        {
            var arguments=Environment.GetCommandLineArgs();int outputAt=Array.IndexOf(arguments,"-earthCandidateReport");string result=outputAt>=0?arguments[outputAt+1]:"/private/tmp/earth-JE-world-detail-result.json";
            try{Run();File.WriteAllText(result,new JObject{{"status","passed"},{"checks",checks},{"scope","Actual JsonUtility/Profile Load/Save/migration/rollback and light policy contracts. Scene illumination, driving performance and geometry acceptance separate."}}.ToString());EditorApplication.Exit(0);}
            catch(Exception e){File.WriteAllText(result,new JObject{{"status","failed"},{"checks",checks},{"error",e.ToString()}}.ToString());Debug.LogException(e);EditorApplication.Exit(1);}
        }
        static void VerifyPresentation()
        {
            var hidden=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            GameObject root=null,lamp=null;Material post=null,head=null;
            try
            {
                root=new GameObject("Owned synthetic mapped lamp fixture");var presentation=root.AddComponent<MappedStreetLightPresentation>();
                typeof(MappedStreetLightPresentation).GetMethod("EnsureAssets",hidden).Invoke(presentation,null);
                post=(Material)typeof(MappedStreetLightPresentation).GetField("postMaterial",hidden).GetValue(presentation);head=(Material)typeof(MappedStreetLightPresentation).GetField("headMaterial",hidden).GetValue(presentation);
                Check(post&&head&&post.enableInstancing&&head.enableInstancing,"actual owned fixture materials support bounded instancing");Check(root.GetComponentsInChildren<Collider>().Length==0,"lamp presentation adds no invisible collider");
                lamp=new GameObject("Owned synthetic street-light pool member");lamp.transform.SetParent(root.transform,false);var light=lamp.AddComponent<Light>();MappedStreetLightPresentation.ConfigureLight(light);
                Check(light.type==LightType.Spot&&light.shadows==LightShadows.None&&light.range==22&&light.intensity>0&&!float.IsNaN(light.intensity)&&!float.IsInfinity(light.intensity),"actual production Light configuration finite and shadow-free");
                var pool=(Light[])typeof(MappedStreetLightPresentation).GetField("pool",hidden).GetValue(presentation);Check(pool.Length==12,"actual light-pool storage finite");pool[0]=light;light.enabled=true;presentation.enabled=false;typeof(MappedStreetLightPresentation).GetMethod("OnDisable",hidden).Invoke(presentation,null);Check(!light.enabled&&presentation.ActiveLights==0,"disabling presentation disables actual pooled light immediately");
                typeof(MappedStreetLightPresentation).GetMethod("OnDestroy",hidden).Invoke(presentation,null);UnityEngine.Object.DestroyImmediate(root);root=null;lamp=null;Check(!post&&!head,"owned presentation materials destroyed with root");
            }
            finally{if(root)UnityEngine.Object.DestroyImmediate(root);else if(lamp)UnityEngine.Object.DestroyImmediate(lamp);}
        }
        public static void Run()
        {
            checks=0;string previous=PlayerProfile.StorageOverride;
            string root=Path.Combine(Path.GetTempPath(),"Earth-WorldDetail-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try
            {
                PlayerProfile.StorageOverride=Path.Combine(root,"profile.json");
                var p=new PlayerProfile{credits=4321,livingScenery=false};
                foreach(WorldDetailSettings.Option option in Enum.GetValues(typeof(WorldDetailSettings.Option)))Check(WorldDetailSettings.Get(p,option)==(option!=WorldDetailSettings.Option.SmoothJunctionFlares&&option!=WorldDetailSettings.Option.OsMapBuildings),"correct default "+option);
                Check(p.Save(),"initial isolated save");
                string garage=JsonUtility.ToJson(p.garage);
                Check(WorldDetailSettings.TrySet(p,WorldDetailSettings.Option.SmoothJunctionFlares,true)&&WorldDetailSettings.TrySet(p,WorldDetailSettings.Option.OsMapBuildings,true),"experimental opt-in saves");
                var optedIn=PlayerProfile.Load();Check(optedIn.smoothJunctionFlares&&optedIn.osMapBuildings,"experimental opt-in survives actual save/load");
                foreach(WorldDetailSettings.Option option in Enum.GetValues(typeof(WorldDetailSettings.Option)))Check(WorldDetailSettings.TrySet(p,option,false),"durable disable "+option);
                var loaded=PlayerProfile.Load();Check(!loaded.LoadBlocked,"load accepted");
                foreach(WorldDetailSettings.Option option in Enum.GetValues(typeof(WorldDetailSettings.Option)))Check(!WorldDetailSettings.Get(loaded,option),"explicit off preserved "+option);
                Check(loaded.credits==4321&&!loaded.livingScenery&&JsonUtility.ToJson(loaded.garage)==garage,"career and previous scenery master preserved");
                var old=JObject.Parse(JsonUtility.ToJson(loaded));
                foreach(string field in new[]{"treeScenery","buildingFacades","streetLampProps","streetLighting","tunnelLighting","ambientTraffic","peopleScenery","animalScenery","smoothJunctionFlares","osMapBuildings","generateRoadsideBarriers","generateRoadSigns","generateTrafficLightProps"})old.Remove(field);
                File.WriteAllText(PlayerProfile.StorageOverride,old.ToString());var migrated=PlayerProfile.Load();Check(!migrated.LoadBlocked,"same-schema missing options accepted");
                foreach(var option in new[]{WorldDetailSettings.Option.Trees,WorldDetailSettings.Option.BuildingFacades,WorldDetailSettings.Option.StreetLampProps,WorldDetailSettings.Option.StreetLighting,WorldDetailSettings.Option.TunnelLighting,WorldDetailSettings.Option.AmbientTraffic,WorldDetailSettings.Option.People,WorldDetailSettings.Option.Animals,WorldDetailSettings.Option.MappedRoadsideBarriers,WorldDetailSettings.Option.RoadSigns,WorldDetailSettings.Option.TrafficLightProps})Check(WorldDetailSettings.Get(migrated,option),"missing option defaults on "+option);
                Check(!migrated.livingScenery,"legacy master disabled remains disabled");
                Check(!migrated.smoothJunctionFlares&&!migrated.osMapBuildings,"older saves default both experimental options off");
                string blocker=Path.Combine(root,"blocked-parent");File.WriteAllText(blocker,"intentional save-failure fixture");PlayerProfile.StorageOverride=Path.Combine(blocker,"profile.json");
                foreach(WorldDetailSettings.Option option in Enum.GetValues(typeof(WorldDetailSettings.Option)))
                {bool before=WorldDetailSettings.Get(migrated,option);Check(!WorldDetailSettings.TrySet(migrated,option,!before),"blocked save refused "+option);Check(WorldDetailSettings.Get(migrated,option)==before,"blocked save rolls choice back "+option);}
                var domain=typeof(GameSession).Assembly.GetType("EarthUnscripted.VehiclePopulation.ActualVehicleRosterDomain",true);
                var constructor=domain.GetConstructor(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(bool),typeof(bool),typeof(bool)},null);
                var slots=domain.GetField("requiredBootSlots",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                var enabled=(System.Collections.Generic.HashSet<string>)slots.GetValue(constructor.Invoke(new object[]{false,false,true}));
                var disabled=(System.Collections.Generic.HashSet<string>)slots.GetValue(constructor.Invoke(new object[]{false,false,false}));
                Check(enabled.Contains("traffic/0")&&enabled.Contains("traffic/23")&&enabled.Contains("player")&&enabled.Contains("police/0"),"ambient-on declares real traffic/player/police cohort");
                Check(!disabled.Contains("traffic/0")&&disabled.Contains("player")&&disabled.Contains("police/0")&&disabled.Count==2,"ambient-off retains player/police requirements with no phantom traffic slots");
                Check(!((bool)domain.GetProperty("IsComplete",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(constructor.Invoke(new object[]{false,false,false}))),"traffic-off unsealed roster remains unavailable, never fake empty safety");
                VerifyPresentation();
                Check(!MappedStreetLightPresentation.Night(1)&&!MappedStreetLightPresentation.Night(.3f),"daylight lights off");Check(MappedStreetLightPresentation.Night(.1f)&&MappedStreetLightPresentation.Night(0),"night lights eligible");
                Check(MappedStreetLightPresentation.MaximumVisible==192&&MappedStreetLightPresentation.MaximumLights==12,"bounded fixture/light capacities");
                var map=JsonUtility.FromJson<NewbridgeWorld.Map>("{\"streetLights\":[{\"id\":\"mapped-test\",\"x\":1,\"y\":2,\"z\":3,\"height\":7,\"dx\":1,\"dz\":0}]}");Check(map.streetLights.Length==1&&map.streetLights[0].Position==new Vector3(1,2,3),"numeric map lamp data crosses actual Unity codec");
            }
            finally{PlayerProfile.StorageOverride=previous;}
        }
    }
}
