using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public static class MapIssueReports
    {
        public const string Format="EarthUnscriptedMapIssueReport1";
        public static string Status {get;private set;}="Export map issues locally, then review and submit them on the website. Nothing is sent automatically.";
        static string Limited(string value,int limit=128)=>string.IsNullOrEmpty(value)?"":value.Substring(0,Math.Min(value.Length,limit));
        public static JObject Snapshot(GameSession session)
        {
            var host=session?.World?.AutomaticWorld;var region=host?.Region;
            return Snapshot(region,host?.Renderer);
        }
        static JObject Snapshot(GeoRegion region,NewbridgePrototype.NewbridgeWorld renderer)
        {
            var issues=new JArray();
            foreach(var area in renderer?.SnapshotMapIssues()??Array.Empty<NewbridgePrototype.NewbridgeWorld.MapIssueArea>())
                foreach(var issue in area.issues)
                {
                    if(issues.Count>=128)break;
                    issues.Add(new JObject { ["code"]=Limited(issue.issueCode),["stage"]=Limited(issue.stage),
                        ["disposition"]=Limited(issue.disposition),["availability"]=Limited(issue.availability),
                        ["scope"]=Limited(issue.scope),["detail"]=Limited(issue.detail,512),
                        ["availabilityMeaning"]=Limited(issue.availabilityMeaning,256),["quality"]=Limited(issue.quality,256),["witnessRows"]=issue.witnessRows,
                        ["nodeId"]=Limited(issue.nodeId,32),["wayId"]=Limited(issue.wayId,32),
                        ["sourceIds"]=new JArray((issue.sourceIds??Array.Empty<string>()).Take(256).Select(id=>Limited(id,32))),
                        ["approachLevel"]=Limited(issue.approachLevelRaw,64),["servedLevels"]=Limited(issue.liftServedLevelsRaw,64),
                        ["areaX"]=area.tileX,["areaZ"]=area.tileZ,["x"]=issue.x,["z"]=issue.z,
                        ["provider"]=Limited(area.provider),["recipe"]=Limited(issue.recipe)});
                }
            return new JObject { ["format"]=Format,["gameVersion"]=ProductIdentity.Version,
                ["workerRecipe"]=WorkerRecipeVersion.Identity,["geometryRecipe"]=GeometryCacheVersion.Identity,
                ["world"]=new JObject { ["latitude"]=region?.latitude??0,["longitude"]=region?.longitude??0 },
                ["issues"]=issues,["scope"]="Game-map diagnostics only. Includes selected map coordinates. No career, driver learning, credentials, device identifiers or raw logs. Out-of-order is game availability, not real-world lift condition." };
        }
        static string lastAutomaticHash;
        public static void RecordAutomatic(GeoRegion region,NewbridgePrototype.NewbridgeWorld renderer)
        {
            if(region==null||!renderer)return;
            try
            {
                var report=Snapshot(region,renderer);
                if(!((JArray)report["issues"]).Any())return;
                byte[] body=Encoding.UTF8.GetBytes(report.ToString());string pin;
                using(var sha=SHA256.Create())pin=BitConverter.ToString(sha.ComputeHash(body)).Replace("-","").ToLowerInvariant();
                if(pin==lastAutomaticHash)return;
                string folder=Path.Combine(SinglePlayerBeta.DataRoot??SinglePlayerBeta.ProductRoot,"Diagnostics");
                Directory.CreateDirectory(folder);string path=Path.Combine(folder,"Earth-Unscripted-map-issues-"+pin+".json");
                if(!File.Exists(path))using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(body,0,body.Length);
                lastAutomaticHash=pin;
                Status="Map issues saved locally. Use the report website to review and submit them. Nothing is sent automatically.";
            }
            catch(Exception error)when(error is IOException||error is UnauthorizedAccessException)
            {Status="Map issues remain in the world diagnostics; a separate report could not be saved. Driving can continue.";}
        }
        public static void Export(GameSession session)
        {
            try
            {
                var report=Snapshot(session);
                if(!((JArray)report["issues"]).Any()){Status="No contained map issues are recorded in the currently loaded areas.";return;}
                string folder=Path.Combine(SinglePlayerBeta.DataRoot??SinglePlayerBeta.ProductRoot,"Diagnostics");
                Directory.CreateDirectory(folder);
                string name="Earth-Unscripted-map-issues-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".json";
                using(var stream=new FileStream(Path.Combine(folder,name),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))writer.Write(report.ToString());
                Status="Saved "+name+". Open the reports folder, then select this file on the report website to review it.";
            }
            catch(Exception error) when(error is IOException||error is UnauthorizedAccessException)
            {Status="Could not save the map issue report. Your driving session can continue.";}
        }
        public static void OpenWebsite()=>Application.OpenURL(ProductIdentity.Website+"/report-map");
    }
}
