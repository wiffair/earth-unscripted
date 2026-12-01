using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class RuntimeQaSilverstoneComparison
    {
        internal const string HistoricalRouteSourceFlag="-earthUnscriptedRacingV2HistoricalRouteSource";
        internal const string HistoricalRouteShaFlag="-earthUnscriptedRacingV2HistoricalRouteSourceSha256";
        static void ValidateHistoricalRouteOptions(string[] args,bool modernRequested,bool learnerRequested,int laps,string checkpointPath)
        {
            bool any=args.Contains(HistoricalRouteSourceFlag)||args.Contains(HistoricalRouteShaFlag);
            if(!any)return;
            Require(args.Count(x=>x==HistoricalRouteSourceFlag)==1&&args.Count(x=>x==HistoricalRouteShaFlag)==1,"Historical route requires one source path and one SHA256");
            string path=Value(args,HistoricalRouteSourceFlag),sha=Value(args,HistoricalRouteShaFlag);
            Require(modernRequested&&learnerRequested&&laps>0&&checkpointPath!=null,"Historical route requires V2 learner and original checkpoint");
            Require(path!=null&&Path.IsPathRooted(path)&&File.Exists(path)&&RacingHistoricalCheckpoint.IsSha256(sha),"Absolute existing historical route source and exact SHA256 required");
        }
        JObject RestoreRacingV2Checkpoint(string[] args,string checkpointPath)
        {
            Require(Path.IsPathRooted(checkpointPath),"Absolute V2 knowledge required");
            byte[] originalBytes=File.ReadAllBytes(checkpointPath);string originalSha=Sha(originalBytes);
            string historicalPath=Value(args,HistoricalRouteSourceFlag);
            if(historicalPath==null)
            {
                modern.RestoreCheckpoint(session,route,JObject.Parse(File.ReadAllText(checkpointPath)));
                return new JObject{["kind"]="versioned V2 knowledge",["source"]=checkpointPath,["sha256"]=originalSha};
            }
            Require(!driving&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession&&PrivateProfileScope(SinglePlayerBeta.DataRoot,SinglePlayerBeta.VerificationOutput,Path.GetTempPath(),Value(args,"-earthUnscriptedSharedProfile"),true,true),"Historical transfer requires admitted private product/profile before driving");
            Require(!modern.IsInstructorReference,"Historical transfer requires learner role");
            byte[] historicalBytes=File.ReadAllBytes(historicalPath);string historicalSha=Sha(historicalBytes);
            Require(historicalSha==Value(args,HistoricalRouteShaFlag),"Historical route source SHA256 mismatch");
            var currentWorld=session.World;var currentRoute=currentWorld.Route;
            Require(ReferenceEquals(currentRoute,route),"Current live world route must remain authoritative");
            GameObject temporary=null;
            try
            {
                // Exactly the native cached-source decoder and geometry finalizer.
                // Never attach historical data to the current session world.
                var historicalRegion=GeoRegion.FromCachedSource(new UTF8Encoding(false,true).GetString(historicalBytes));
                Require(historicalRegion!=null&&historicalRegion.circuit,"Historical source must be a circuit");
                temporary=new GameObject("Inactive historical-route knowledge geometry");temporary.hideFlags=HideFlags.HideAndDontSave;temporary.SetActive(false);
                var builder=temporary.AddComponent<WorldBuilder>();builder.PrepareRegionGeometry(historicalRegion);
                Require(!temporary.activeInHierarchy&&temporary.GetComponentsInChildren<Renderer>(true).Length==0&&temporary.GetComponentsInChildren<Collider>(true).Length==0&&temporary.GetComponentsInChildren<Light>(true).Length==0,"Historical helper must remain geometry-only and inactive");
                var witness=new RacingHistoricalCheckpoint(originalBytes,checkpointPath,originalSha);
                var transfer=modern.TransferHistoricalCheckpoint(session,builder.Route,currentRoute,witness);
                Require(ReferenceEquals(session.World,currentWorld)&&ReferenceEquals(session.World.Route,currentRoute),"Historical transfer changed current live route");
                var receipt=transfer.ToJson();receipt["kind"]="strict historical-route knowledge transfer";
                receipt["source"]=checkpointPath;receipt["sha256"]=originalSha;
                receipt["historicalRouteSource"]=historicalPath;receipt["historicalRouteSourceSha256"]=historicalSha;
                receipt["currentRouteFingerprint"]=RacingDriverV2.Fingerprint(currentRoute);
                receipt["currentCircuitId"]=currentRoute.Region?.id;
                receipt["currentSourceMetadataScope"]="Current circuit manifest/build receipts supply current-source file provenance; historical payload is only historical knowledge provenance.";
                return receipt;
            }
            finally
            {
                if(temporary){if(Application.isPlaying)UnityEngine.Object.Destroy(temporary);else UnityEngine.Object.DestroyImmediate(temporary);}
            }
        }
    }
}
