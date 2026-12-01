using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    // Context-scoped Stig knowledge. Never reads/writes a career or replaces corrupt knowledge.
    public sealed class DriverKnowledgeLibrary
    {
        public const string Recipe="ordinary-stig-practice-v1";
        readonly string context,key,folder,latest,expectedRoute,expectedDriver;
        string expectedLatestHash;
        public string Folder=>folder;
        public DriverKnowledgeLibrary(string trustedDataRoot,string context,string expectedRouteFingerprint=null,string driverName="Stig")
        {
            if(string.IsNullOrWhiteSpace(trustedDataRoot)||!Path.IsPathRooted(trustedDataRoot)||string.IsNullOrWhiteSpace(context)||context.Length>16000)throw new ArgumentException("Trusted absolute knowledge root and complete context required");
            this.context=context;expectedDriver=driverName;key=Hash(Encoding.UTF8.GetBytes(context));
            if(expectedRouteFingerprint!=null&&(expectedRouteFingerprint.Length!=64||expectedRouteFingerprint.Any(c=>!(c>='a'&&c<='f'||c>='0'&&c<='9'))))throw new ArgumentException("Exact source route fingerprint required");expectedRoute=expectedRouteFingerprint;
            NamedDriverExperience.Validate(driverName);folder=Path.Combine(Path.GetFullPath(trustedDataRoot),"DriverKnowledge","RacingV2",driverName+"90",key);latest=Path.Combine(folder,"latest.json");
        }
        public JObject Load()
        {
            if(!File.Exists(latest)){expectedLatestHash=null;return null;}
            byte[] bytes=File.ReadAllBytes(latest);if(bytes.Length>20000000)throw new InvalidDataException("Stig knowledge exceeds capacity; original retained");
            JObject envelope;using(var reader=new JsonTextReader(new StringReader(Encoding.UTF8.GetString(bytes)))){reader.DateParseHandling=DateParseHandling.None;envelope=JObject.Load(reader);}
            if((int?)envelope["schema"]!=1||(string)envelope["recipe"]!=Recipe||(string)envelope["context"]!=context||(string)envelope["contextHash"]!=key||(string)envelope["routeFingerprint"]!=expectedRoute||(string)envelope["sha256"]!=Digest(envelope)||!(envelope["checkpoint"] is JObject checkpoint))throw new InvalidDataException("Unknown/corrupt Stig knowledge; original retained");
            ValidateContextCheckpoint(checkpoint);expectedLatestHash=Hash(bytes);return (JObject)checkpoint.DeepClone();
        }
        public string Save(JObject checkpoint,JObject report)
        {
            ValidateContextCheckpoint(checkpoint);if(report==null)throw new ArgumentNullException(nameof(report));
            Directory.CreateDirectory(folder);
            using(var lease=new FileStream(Path.Combine(folder,".write-lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            {
                string actual=File.Exists(latest)?Hash(File.ReadAllBytes(latest)):null;
                if(actual!=expectedLatestHash)throw new IOException("Stig knowledge changed in another writer; both versions retained, no overwrite");
                var envelope=(JObject)Canonical(new JObject{["schema"]=1,["recipe"]=Recipe,["context"]=context,["contextHash"]=key,["routeFingerprint"]=expectedRoute,["savedUtc"]=DateTimeOffset.UtcNow.ToString("O"),["checkpoint"]=checkpoint.DeepClone(),["lastReport"]=report.DeepClone()});envelope["sha256"]=Digest(envelope);
                string archive=Path.Combine(folder,"experience-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ")+"-"+Guid.NewGuid().ToString("N")+".json");
                byte[] bytes=Encoding.UTF8.GetBytes(envelope.ToString(Formatting.Indented));
                using(var history=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){history.Write(bytes,0,bytes.Length);history.Flush(true);}
                string temporary=Path.Combine(folder,".pending-"+Guid.NewGuid().ToString("N")+".json");
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes,0,bytes.Length);stream.Flush(true);}
                if(File.Exists(latest))File.Replace(temporary,latest,Path.Combine(folder,"previous-"+Guid.NewGuid().ToString("N")+".json"));else File.Move(temporary,latest);
                expectedLatestHash=Hash(bytes);return archive;
            }
        }
        void ValidateContextCheckpoint(JObject checkpoint){ValidateCheckpoint(checkpoint);if((expectedDriver=="Fred")!=(checkpoint["experientialDriverV1"] is JObject))throw new InvalidDataException("Named driver model mismatch; originals retained");if(expectedRoute!=null&&(string)checkpoint["routeFingerprint"]!=expectedRoute)throw new InvalidDataException("Knowledge source geometry changed; prior context retained");}
        public static void ValidateCheckpoint(JObject checkpoint)
        {
            if(checkpoint==null||(string)checkpoint["kind"]!="RacingDriverV2/knowledge"||(int?)checkpoint["schemaVersion"]!=1||((string)checkpoint["driverRole"]??"Learner")!="Learner"||(string)checkpoint["sha256"]!=Digest(checkpoint)||!(checkpoint["profile"] is JObject))throw new InvalidDataException("Only valid checksummed Stig90 learner knowledge may be stored");
            double skill=(double?)checkpoint["profile"]["Skill"]??-1,ability=(double?)checkpoint["profile"]["NaturalAbility"]??-1;
            if(checkpoint["experientialDriverV1"] is JObject experiential){var model=FredDriverMind.Restore(experiential);if(Math.Abs(skill-model.Skill)>1e-9||ability!=model.NaturalAbility)throw new InvalidDataException("Fred rating mismatch");}
            else if(double.IsNaN(skill)||double.IsInfinity(skill)||double.IsNaN(ability)||double.IsInfinity(ability)||Math.Abs(skill-.9)>1e-8||Math.Abs(ability-.9)>1e-8)throw new InvalidDataException("Stig ability/profile mismatch");
        }
        public static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        // Seal the exact numeric representation that will be written. A float's
        // short JSON spelling must not be hashed as a different expanded double.
        public static JObject Seal(JObject value)
        {
            var result=(JObject)Canonical(value);result.Remove("sha256");
            result["sha256"]=Digest(result);return result;
        }
        public static JObject Parse(string text)
        {
            using(var reader=new JsonTextReader(new StringReader(text)))
            {reader.DateParseHandling=DateParseHandling.None;return JObject.Load(reader);}
        }
        public static string Digest(JObject value){var copy=(JObject)Canonical(value);copy.Remove("sha256");return Hash(Encoding.UTF8.GetBytes(copy.ToString(Formatting.None)));}
        static JToken Canonical(JToken value)
        {
            if(value is JObject o){var result=new JObject();foreach(var p in o.Properties().OrderBy(x=>x.Name,StringComparer.Ordinal))result[p.Name]=Canonical(p.Value);return result;}
            if(value is JArray a){var result=new JArray();foreach(var item in a)result.Add(Canonical(item));return result;}
            return value.Type==JTokenType.Float?new JValue(Convert.ToDouble(((JValue)value).Value,CultureInfo.InvariantCulture)):value.DeepClone();
        }
    }
}
