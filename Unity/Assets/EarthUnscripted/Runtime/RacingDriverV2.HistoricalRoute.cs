using System;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted
{
    // An immutable byte witness, not a replacement checkpoint schema. Host IO is
    // deliberately outside the driver; both original checksums remain authoritative.
    public sealed class RacingHistoricalCheckpoint
    {
        readonly byte[] bytes;
        public string Source { get; }
        public string FileSha256 { get; }
        public RacingHistoricalCheckpoint(byte[] originalBytes,string source,string expectedFileSha256)
        {
            if(originalBytes==null||originalBytes.Length==0||originalBytes.Length>16000000||string.IsNullOrWhiteSpace(source))throw new ArgumentException("Original checkpoint bytes/source required");
            if(!IsSha256(expectedFileSha256))throw new ArgumentException("Explicit original file SHA256 required");
            bytes=(byte[])originalBytes.Clone();Source=source;FileSha256=Digest(bytes);
            if(FileSha256!=expectedFileSha256)throw new ArgumentException("Original checkpoint file checksum failed");
        }
        internal JObject Original()=>JObject.Parse(new UTF8Encoding(false,true).GetString(bytes));
        internal static bool IsSha256(string value)
        {if(value==null||value.Length!=64)return false;foreach(char c in value)if(!(c>='0'&&c<='9'||c>='a'&&c<='f'))return false;return true;}
        internal static string Digest(byte[] value)
        {using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(value)).Replace("-","").ToLowerInvariant();}
    }

    public sealed class RacingRouteKnowledgeTransferReceipt
    {
        readonly JObject provenance;
        public string OriginalFileSha256 { get; }
        public string FromRouteFingerprint { get; }
        public string ToRouteFingerprint { get; }
        public int CompletedLearningLaps { get; }
        public string DerivedCheckpointSha256 { get; }
        internal RacingRouteKnowledgeTransferReceipt(JObject provenance,JObject derived)
        {
            this.provenance=(JObject)provenance.DeepClone();OriginalFileSha256=(string)provenance["originalFileSha256"];
            FromRouteFingerprint=(string)provenance["fromRouteFingerprint"];ToRouteFingerprint=(string)provenance["toRouteFingerprint"];
            CompletedLearningLaps=(int)derived["completedLearningLaps"];DerivedCheckpointSha256=(string)derived["sha256"];
        }
        public JObject ToJson()
        {var value=(JObject)provenance.DeepClone();value["derivedCheckpointSha256"]=DerivedCheckpointSha256;return value;}
    }

    public sealed partial class RacingDriverV2
    {
        // Explicit opt-in transfer. RestoreCheckpoint's same-route contract is
        // unchanged. Never waive, relabel or re-sign the supplied original.
        public RacingRouteKnowledgeTransferReceipt TransferHistoricalCheckpoint(GameSession session,RoutePath historicalRoute,RoutePath currentRoute,RacingHistoricalCheckpoint source)
        {
            if(session==null||historicalRoute==null||currentRoute==null||source==null)throw new ArgumentNullException("Historical transfer requires session, both routes and original bytes");
            if(IsInstructorReference)throw new ArgumentException("Historical learning transfer requires learner role");
            string from=Fingerprint(historicalRoute),to=Fingerprint(currentRoute);
            if(from==to)throw new ArgumentException("Same-route knowledge uses normal RestoreCheckpoint");
            var original=source.Original();
            if((string)original["driverRole"]!="Learner")throw new ArgumentException("Historical transfer cannot adopt instructor knowledge");
            // Strict production restore validates original parent, source, profile,
            // capability and nested learner checksum before any transfer occurs.
            RestoreCheckpoint(session,historicalRoute,original);
            BeginLap(session,currentRoute,true,completedLaps);
            var after=ExportCheckpoint();
            var provenance=new JObject{
                ["event"]="historicalRouteKnowledgeTransferred",["schemaVersion"]=1,
                ["originalSource"]=source.Source,["originalFileSha256"]=source.FileSha256,
                ["originalCheckpointSha256"]=original["sha256"]?.DeepClone(),
                ["originalNestedLearnerSha256"]=original["cornerLearningV1"]?["learner"]?["sha256"]?.DeepClone(),
                ["fromRouteFingerprint"]=from,["toRouteFingerprint"]=to,
                ["completedLearningLaps"]=completedLaps,
                ["originalHistoricalRecordCount"]=(original["cornerLearningV1"]?["learner"]?["records"] as JArray)?.Count??0,
                ["retainedHistoricalRecordCount"]=(after["cornerLearningV1"]?["learner"]?["records"] as JArray)?.Count??0,
                ["fromLearningContext"]=original["cornerLearningV1"]?["activeContext"]?.DeepClone(),
                ["toLearningContext"]=after["cornerLearningV1"]?["activeContext"]?.DeepClone(),
                ["newContextCalibrationQualified"]=(bool?)after["cornerLearningV1"]?["calibrationQualified"]??false,
                ["originalMetadata"]=new JObject{
                    ["kind"]=original["kind"]?.DeepClone(),["schemaVersion"]=original["schemaVersion"]?.DeepClone(),
                    ["driverRole"]=original["driverRole"]?.DeepClone(),["profile"]=original["profile"]?.DeepClone(),
                    ["scope"]=original["scope"]?.DeepClone()},
                ["scope"]="Strict original historical-route restore, then normal current-route BeginLap. Retain ability, general response, history and old contextual policies; current route/setup must collect its own calibration and comparable evidence."
            };
            events.Add(provenance.DeepClone());
            return new RacingRouteKnowledgeTransferReceipt(provenance,ExportCheckpoint());
        }
    }
}
