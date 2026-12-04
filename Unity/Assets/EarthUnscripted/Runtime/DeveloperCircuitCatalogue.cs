using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Packs;
namespace EarthUnscripted
{
    public sealed class DeveloperCircuitOption
    {
        public string Id,Name,Kind,Payload,Sha256,LayoutId,ExpectedRouteHash,Status;public JObject SourceMetadata;
        public string Label=>Name+" · "+Status;
    }
    public sealed class DeveloperCircuitSelection
    {
        public string RegionId,RouteHash,Name,Status;
    }
    // Developer-only catalogue is an index of source pins, never an admission waiver.
    // Every selected current-format pack follows the ordinary strict importer/reader.
    public static class DeveloperCircuitCatalogue
    {
        public const string DefaultId="current-spielberg-main";
        static DeveloperCircuitOption[] options;public static string CatalogueStatus {get;private set;}="";
        public static IReadOnlyList<DeveloperCircuitOption> Options
        {
            get
            {
                if(options!=null)return options;var result=new List<DeveloperCircuitOption>{new DeveloperCircuitOption{Id=DefaultId,Name="Spielberg GP main",Kind="verified-ei",Status="CURRENT GAME BASELINE",ExpectedRouteHash=DeveloperTrackSession.RouteHash}};
                string path=Path.Combine(Application.streamingAssetsPath,"DeveloperTracks","catalogue.json");
                try
                {
                    if(File.Exists(path))
                    {
                        if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("Developer circuit catalogue exceeds capacity");JObject index;using(var reader=new JsonTextReader(new StringReader(File.ReadAllText(path))){DateParseHandling=DateParseHandling.None})index=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                        if((string)index["format"]!="EarthUnscriptedDeveloperCircuitCatalogue1"||!(index["entries"] is JArray entries)||entries.Count>128)throw new InvalidDataException("Unsupported developer circuit catalogue");var ids=new HashSet<string>{DefaultId};
                        foreach(var token in entries)
                        {
                            if(!(token is JObject item)||(bool?)item["admissible"]!=true)continue;string id=(string)item["id"],kind=(string)item["kind"],payload=(string)item["payload"],hash=(string)item["sha256"];
                            if(string.IsNullOrWhiteSpace(id)||id.Length>80||!ids.Add(id)||!(kind=="geo-region"||kind=="worldpack")||string.IsNullOrWhiteSpace(payload)||Path.GetFileName(payload)!=payload||hash==null||hash.Length!=64||hash.Any(c=>!(c>='0'&&c<='9'||c>='a'&&c<='f')))throw new InvalidDataException("Invalid developer circuit index entry");
                            result.Add(new DeveloperCircuitOption{Id=id,Name=(string)item["name"]??id,Kind=kind,Payload=payload,Sha256=hash,LayoutId=(string)item["layoutId"],ExpectedRouteHash=(string)item["routeFingerprint"],Status=(string)item["status"]??"UNVERIFIED · FOR TESTING",SourceMetadata=(JObject)item.DeepClone()});
                        }
                        CatalogueStatus="Additional catalogue entries are source-format checks only; native driving remains unverified unless explicitly recorded.";
                    }
                }
                catch(Exception error){CatalogueStatus="Additional circuits unavailable: "+error.Message;Debug.LogWarning(CatalogueStatus);result.RemoveAll(x=>x.Id!=DefaultId);}
                options=result.ToArray();return options;
            }
        }
        static string FileHash(string path){using(var hash=SHA256.Create())using(var file=File.OpenRead(path))return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant();}
        public static JObject Metadata(string id)=>Options.Single(x=>x.Id==id).SourceMetadata?.DeepClone() as JObject;
        public static DeveloperCircuitSelection Prepare(string id)
        {
            if(!DeveloperLoanScope.Authorized||!SinglePlayerBeta.OwnsSession)throw new InvalidOperationException("Private developer circuit session required");var row=Options.SingleOrDefault(x=>x.Id==id);if(row==null)throw new InvalidOperationException("Selected circuit is not admitted by this candidate catalogue");
            if(row.Kind=="verified-ei"){DeveloperTrackSession.PrepareFixture();return new DeveloperCircuitSelection{RegionId=DeveloperTrackSession.FixtureId,RouteHash=DeveloperTrackSession.RouteHash,Name=row.Name,Status=row.Status};}
            string source=Path.Combine(Application.streamingAssetsPath,"DeveloperTracks",row.Payload);if(FileHash(source)!=row.Sha256)throw new InvalidDataException("Bundled circuit source hash differs: "+row.Name);
            GeoRegion region;string regionId;
            if(row.Kind=="worldpack")
            {
                string root=RegionalPackActivation.LibraryRoot();DeveloperTrackSession.RequirePrivateChild(Path.Combine(root,"scope-check.json"));var store=new WorldPackStore(root);var installed=store.Install(source,CancellationToken.None);var catalogue=WorldPackCircuitReader.OpenVerified(store,installed,PackCircuitSources.Readers(Application.version));var layout=catalogue.Layout(row.LayoutId);if(!layout.Readable)throw new InvalidDataException("Selected pack layout is unreadable");var reference=WorldPackCircuitReference.For(installed.Manifest,layout);reference.Store(root);
                var capture=new PackCircuitSources.Captured(root,Application.version,reference.Token);region=WorldSnapshotCodec.DecodeBootSource(capture.Read(CancellationToken.None),out _);capture.BindOwned(region,CancellationToken.None);regionId=reference.Token;
            }
            else
            {
                if(new FileInfo(source).Length>EarthUnscripted.Core.DataPackageRules.MaximumFileBytes)throw new InvalidDataException("Developer Geo source exceeds capacity");string raw=File.ReadAllText(source);var header=JsonUtility.FromJson<GeoRegion>(raw);if(header==null||!header.circuit||string.IsNullOrWhiteSpace(header.id))throw new InvalidDataException("Current circuit GeoRegion source required");regionId="download-dev-track-"+row.Sha256.Substring(0,20);var rx=new System.Text.RegularExpressions.Regex("\\\"id\\\"\\s*:\\s*\\\""+System.Text.RegularExpressions.Regex.Escape(header.id)+"\\\"");if(rx.Matches(raw).Count!=1)throw new InvalidDataException("Single source circuit identity required");string fixture=rx.Replace(raw,"\"id\":\""+regionId+"\"",1);region=GeoRegion.FromCachedSource(fixture);string path=DeveloperTrackSession.RequirePrivateChild(RegionCache.PathFor(regionId));Directory.CreateDirectory(Path.GetDirectoryName(path));if(File.Exists(path)){if(File.ReadAllText(path)!=fixture)throw new IOException("Existing private developer source differs; retained without overwrite");}else File.WriteAllText(path,fixture);
            }
            if(!region.circuit)throw new InvalidDataException("Selected developer source is not a circuit");var temporary=new GameObject("Developer catalogue inactive source verification");temporary.SetActive(false);string fingerprint;
            try{var world=temporary.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(region);if(!world.Route.IsClosed||world.Route.Length<100)throw new InvalidDataException("Closed circuit of at least100m required");fingerprint=RacingDriverV2.Fingerprint(world.Route);if(!string.IsNullOrEmpty(row.ExpectedRouteHash)&&row.ExpectedRouteHash!=fingerprint)throw new InvalidDataException("Developer track actual route fingerprint differs");}finally{UnityEngine.Object.Destroy(temporary);}
            return new DeveloperCircuitSelection{RegionId=regionId,RouteHash=fingerprint,Name=row.Name,Status=row.Status};
        }
    }
}
