using System;using System.IO;using System.Linq;using System.Security.Cryptography;using Newtonsoft.Json.Linq;using UnityEditor;
namespace EarthUnscripted.Editor
{
    public static class WorldLoadingSeedPreparation
    {
        static string Hash(string path){using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-","").ToLowerInvariant();}
        public static void Run()
        {
            var root=Environment.GetEnvironmentVariable("WORLD_LOADING_NATIVE_SETUP");var reports=new JArray();bool passed=true;
            foreach(var entry in JArray.Parse(File.ReadAllText(Path.Combine(root,"manifest.json"))))
            {
                var result=new JObject{["location"]=entry["location"],["passed"]=false};reports.Add(result);
                try
                {
                    string input=(string)entry["input"];if(Hash(input)!=(string)entry["sha256"])throw new Exception("Bootstrap input hash changed");
                    var data=JObject.Parse(File.ReadAllText(input));var place=data["place"].ToObject<WorldPlace>();
                    string osmPath=(string)data["osmPath"];if(Hash(osmPath)!=(string)data["osmSHA256"])throw new Exception("Retained OSM hash changed");
                    var region=GlobalRegions.Convert(place,File.ReadAllText(osmPath),data["heights"].ToObject<float[]>(),(int)data["gridSide"],(float)data["size"]);
                    region.attribution="© OpenStreetMap contributors; approximate Mapzen Terrarium bootstrap, actual source hashes in seed-input.json. Streamed survey/approximate preparation remains required.";
                    if(!AutomaticWorldHost.Eligible(region))throw new Exception("Bootstrap is not an ordinary automatic world source");
                    string json=WorldFieldJson.Write(region);WorldSnapshotCodec.DecodeBootSource(json,out _);
                    string folder=Path.GetDirectoryName(input),seed=Path.Combine(folder,"boot-seed.json"),spec=Path.Combine(folder,"native-spec.json");File.WriteAllText(seed,json);
                    File.WriteAllText(spec,new JObject{["location"]=entry["location"],["latitude"]=place.latitude,["longitude"]=place.longitude,["countryCode"]=place.country_code,["sourceWay"]=data["sourceWay"],["bootSeedSHA256"]=Hash(seed),["terrainQuality"]=data["terrainQuality"]}.ToString());
                    result["passed"]=true;result["seed"]=seed;result["spec"]=spec;result["region"]=region.id;result["roads"]=region.roads.Length;
                }
                catch(Exception error){passed=false;result["error"]=error.ToString();UnityEngine.Debug.LogException(error);}
            }
            File.WriteAllText(Path.Combine(root,"seed-preparation.json"),new JObject{["passed"]=passed,["scope"]="Source bootstrap only; actual native startup/driving not verified",["locations"]=reports}.ToString());EditorApplication.Exit(passed?0:1);
        }
    }
}
