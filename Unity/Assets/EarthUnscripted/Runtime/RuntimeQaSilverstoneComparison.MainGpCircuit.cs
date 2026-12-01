using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class RuntimeQaSilverstoneComparison
    {
        const string MainGpManifestSha="1e3dcae3a010801705d16f7c584c6bffbffe426ce7934a5b344782c269efe2a5";
        const string MainGpSourceSha="a5b73626d7708c98a8dad6f83a7d5225e2c612675578bf8f45ab42d6a55bff71";
        const string MainGpEvidenceSha="25017bf542383cede468ed826695257ba837e5541fae8421b508b73e3271990c";
        const string MainGpOriginalId="spielberg-gp-main-2026-styria-als2022-2023-gha-12m-candidate-EI1";
        const string MainGpFixtureId="download-circuit-proof-spielberg-main-ei1";
        static string ExpectedCircuitIdFromAdmission(string manifestSha,string receiptManifestSha,string receiptFixtureId,string receiptSourceSha)
        {
            Require(manifestSha==receiptManifestSha,"Live circuit manifest differs from admitted fixture receipt");
            string expected,source;
            if(manifestSha==MainGpManifestSha){expected=MainGpFixtureId;source=MainGpSourceSha;}
            else if(manifestSha=="b97d851f0e114c735cd7c8ae1b29bdce0de4f033310a1a237c5870782080736e")
            {expected="download-circuit-proof-spielberg";source="46dd9a8c7c54671a40b3accc146ae2c742b49164a5dc66d6e6b9fbf8398a5a59";}
            else throw new InvalidOperationException("No exact admitted comparison manifest identity");
            Require(receiptFixtureId==expected&&receiptSourceSha==source,"Admitted circuit receipt identity/source mismatch");
            return expected;
        }
        static string ExpectedConfiguredCircuitId(string[] args)
        {
            string manifestPath=Value(args,"-earthUnscriptedComparisonCircuitManifest");
            if(manifestPath==null)return "silverstone";
            Require(Path.IsPathRooted(manifestPath)&&SinglePlayerBeta.VerificationOutput!=null,"Expected circuit requires admitted manifest/output");
            var admitted=JObject.Parse(File.ReadAllText(Path.Combine(SinglePlayerBeta.VerificationOutput,"circuit-fixture-receipt.json")));
            return ExpectedCircuitIdFromAdmission(Sha(File.ReadAllBytes(manifestPath)),(string)admitted["manifestSHA256"],(string)admitted["fixtureId"],(string)admitted["sourceSHA256"]);
        }
        // Pure byte/geometry preparation, shared with inactive root qualification.
        // All live IO remains behind ConfigureIsolatedCircuit's existing guards.
        static JObject BuildMainGpCircuitFixture(byte[] manifestBytes,byte[] sourceBytes,byte[] evidenceBytes)
        {
            Require(Sha(manifestBytes)==MainGpManifestSha,"Expected exact corrected GP-main candidate manifest");
            Require(Sha(sourceBytes)==MainGpSourceSha,"Expected exact corrected GP-main source");
            Require(Sha(evidenceBytes)==MainGpEvidenceSha,"Expected exact corrected GP-main source evidence");
            var manifest=JObject.Parse(new UTF8Encoding(false,true).GetString(manifestBytes));
            Require((string)manifest["format"]=="RoadRushCircuitGeoCandidate2"&&(string)manifest["venueId"]=="spielberg"&&(bool?)manifest["runtimeAdmission"]==false,"Corrected main remains diagnostic-only");
            Require((string)manifest["payload"]=="spielberg-gp-main-12m.json"&&(string)manifest["sha256"]==MainGpSourceSha,"Exact corrected main sibling payload");
            Require((string)manifest["layoutSha256"]=="57bcd54d9a23651a7b0117de4ca0241fb7ac19c8a93ebebd98e862e98c265a8a"&&
                (string)manifest["elevation"]?["sha256"]=="679faa19e2c68f8db9497809fb35a81925ef6350b59a421a7fb3f7734f9dee52"&&
                (string)manifest["elevation"]?["sourceEvidenceSha256"]==MainGpEvidenceSha,"Exact main layout/ALS evidence references");
            string raw=new UTF8Encoding(false,true).GetString(sourceBytes);
            var geo=JsonUtility.FromJson<GeoRegion>(raw);
            Require(geo!=null&&geo.id==MainGpOriginalId&&geo.circuit&&geo.roads!=null&&geo.roads.Length==1&&geo.route!=null&&geo.route.Length==1078&&geo.route[0]==geo.route[1077],"Exact closed corrected source geometry");
            float sourceWidth=geo.roads[0].width;
            Require(geo.preparedWidths&&sourceWidth==12,"Explicit source12m corridor must bypass legacy width expansion");
            var rx=new System.Text.RegularExpressions.Regex("\\\"id\\\"\\s*:\\s*\\\""+MainGpOriginalId+"\\\"");
            Require(rx.Matches(raw).Count==1,"Single corrected original identity");
            string fixture=rx.Replace(raw,"\"id\":\""+MainGpFixtureId+"\"",1);
            GameObject temporary=null;
            try
            {
                // Use the actual cached-source decoder/finalizer, never a guessed
                // Python fingerprint or a live world replacement.
                var admitted=GeoRegion.FromCachedSource(fixture);
                Require(admitted.roads[0].width==12,"Actual decoder preserves declared12m corridor");
                temporary=new GameObject("Inactive corrected GP-main fixture geometry");temporary.hideFlags=HideFlags.HideAndDontSave;temporary.SetActive(false);
                var world=temporary.AddComponent<WorldBuilder>();world.PrepareRegionGeometry(admitted);
                Require(!temporary.activeInHierarchy&&temporary.GetComponentsInChildren<Renderer>(true).Length==0&&temporary.GetComponentsInChildren<Collider>(true).Length==0&&temporary.GetComponentsInChildren<Light>(true).Length==0,"Corrected fixture helper remains inactive geometry-only");
                string fingerprint=RacingDriverV2.Fingerprint(world.Route);
                Require(world.Route.IsClosed&&world.Route.Points.Length==1078&&fingerprint=="4f5f29e429ed750df7dacf72797d8fee8cf006042881475facbd0f999896912b","Exact actual corrected main route fingerprint");
                var receipt=new JObject{["originalId"]=MainGpOriginalId,["fixtureId"]=MainGpFixtureId,["layoutKind"]="GP main-only OSM/ALS declared12m candidate EI1",["sourceSHA256"]=MainGpSourceSha,["fixtureSHA256"]=Sha(Encoding.UTF8.GetBytes(fixture)),["manifestSHA256"]=MainGpManifestSha,["sourceEvidenceSHA256"]=MainGpEvidenceSha,["routeFingerprint"]=fingerprint,["routePoints"]=world.Route.Points.Length,["nativeLengthMetres"]=world.Route.Length,
                    ["sourceRoadWidthMetres"]=sourceWidth,["decodedRoadWidthMetres"]=admitted.roads[0].width,["widthQualification"]="Declared12m source corridor is preserved by explicit preparedWidths=true; no1.35 decoder expansion. Local station widths/paint are not surveyed. No official white-line width acceptance is inferred.",
                    ["runtimeAdmission"]=false,["physicalAdmission"]=false,["scope"]="Private Brook diagnostic of exact corrected main-only candidate, with actual base/full fixture separately recorded. Only region id renamed in disposable copy; original geometry/source heights unchanged. Not normal menu/library admission, surveyed pavement/start/width authority, physical lap acceptance or a transfer of old hybrid timing results.",
                    ["provenanceQualification"]="Exact manifest/source/evidence bytes verified. Layout/rawOSM/ALS hashes inside pinned manifest identify reviewed retained sources; runtime does not reread or revalidate the large original raster/raw files."};
                return new JObject{["fixture"]=fixture,["receipt"]=receipt};
            }
            finally{if(temporary){if(Application.isPlaying)UnityEngine.Object.Destroy(temporary);else UnityEngine.Object.DestroyImmediate(temporary);}}
        }
        static bool TryConfigureMainGpCircuit(PlayerProfile profile,string[] args,string manifestPath,byte[] manifestBytes,bool verifyOnly)
        {
            // Unknown bytes continue to the unchanged old exact retained-source
            // guard, which refuses them. This is one pinned added candidate only.
            if(Sha(manifestBytes)!=MainGpManifestSha)return false;
            string parent=Path.GetDirectoryName(manifestPath);
            byte[] source=File.ReadAllBytes(Path.Combine(parent,"spielberg-gp-main-12m.json")),evidence=File.ReadAllBytes(Path.Combine(parent,"source-evidence.json"));
            var prepared=BuildMainGpCircuitFixture(manifestBytes,source,evidence);string fixture=(string)prepared["fixture"];
            string path=RegionCache.PathFor(MainGpFixtureId);
            if(File.Exists(path))Require((RuntimeQaStigPracticeProof.Requested||NamedCircuitPractice.Requested)&&File.ReadAllText(path)==fixture,"Fresh corrected-main comparison fixture or byte-identical retained ordinary-practice fixture required");
            else{Require(!verifyOnly,"Retained corrected-main ordinary-practice fixture missing");File.WriteAllText(path,fixture);}
            if(!verifyOnly){profile.region=MainGpFixtureId;profile.customStart=false;profile.trackMode=0;}
            string output=SinglePlayerBeta.VerificationOutput;
            File.WriteAllBytes(Path.Combine(output,"spielberg-original-source.json"),source);
            File.WriteAllBytes(Path.Combine(output,"spielberg-original-manifest.json"),manifestBytes);
            File.WriteAllBytes(Path.Combine(output,"spielberg-source-evidence.json"),evidence);
            File.WriteAllText(Path.Combine(output,"circuit-fixture-receipt.json"),prepared["receipt"].ToString());
            return true;
        }
    }
}
