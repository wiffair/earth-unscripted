using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted.RoadStudy
{
    public sealed class StigRoadKnowledgeSeed
    {
        public readonly double BrakeFeel,YawFeel,SpeedUse;public readonly string KnowledgeChecksum,VehicleIdentity,WeatherIdentity,FileSha256;
        public readonly JObject Receipt,InitialPhysicalState;public readonly string InitialPhysicalStateSha256;
        public StigRoadKnowledgeSeed(byte[] bytes,string expectedFileSha256,string vehicleIdentity,string weatherIdentity):this(bytes,expectedFileSha256,vehicleIdentity,weatherIdentity,false){}
        // Explicit developer transfer remains a distinct kind; formal benchmark constructor stays same-car strict.
        internal static StigRoadKnowledgeSeed CreateDeveloperQualified(byte[] bytes,string expectedFileSha256,string vehicleIdentity,string weatherIdentity)=>new StigRoadKnowledgeSeed(bytes,expectedFileSha256,vehicleIdentity,weatherIdentity,true);
        StigRoadKnowledgeSeed(byte[] bytes,string expectedFileSha256,string vehicleIdentity,string weatherIdentity,bool developerQualifiedTransfer)
        {
            FileSha256=Hash(bytes);if(FileSha256!=expectedFileSha256)throw new ArgumentException("Road knowledge file identity mismatch");
            var envelope=JObject.Parse(Encoding.UTF8.GetString(bytes));
            if((int?)envelope["schema"]!=1||(string)envelope["kind"]!=(developerQualifiedTransfer?"developer-qualified-general-feel-road-seed":"same-car-general-feel-road-seed")||(string)envelope["vehicleSetupIdentity"]!=vehicleIdentity||(string)envelope["weatherIdentity"]!=weatherIdentity)throw new ArgumentException("Road transfer requires exact declared vehicle/setup/weather context");
            InitialPhysicalState=envelope["initialPhysicalState"] as JObject;InitialPhysicalStateSha256=(string)envelope["initialPhysicalStateSha256"];if(InitialPhysicalState==null||InitialPhysicalStateSha256!=CanonicalHash(InitialPhysicalState))throw new ArgumentException("Initial physical condition snapshot checksum failed");
            var k=envelope["checkpoint"] as JObject;if(k==null||(string)k["kind"]!="RacingDriverV2/knowledge"||(int?)k["schemaVersion"]!=1||((string)k["driverRole"]??"Learner")!="Learner")throw new ArgumentException("Unknown retained Stig knowledge");
            var copy=(JObject)Canonical(k);copy.Remove("sha256");KnowledgeChecksum=Hash(Encoding.UTF8.GetBytes(copy.ToString(Newtonsoft.Json.Formatting.None)));
            if((string)k["sha256"]!=KnowledgeChecksum)throw new ArgumentException("Retained Stig knowledge checksum failed");
            if(Math.Abs((double)k["profile"]["Skill"]-.9)>1e-8||Math.Abs((double)k["profile"]["NaturalAbility"]-.9)>1e-8)throw new ArgumentException("Road comparison requires unchanged Stig90 ability");
            BrakeFeel=(double)k["brakeGain"];YawFeel=(double)k["yawResponseGain"];SpeedUse=(double?)k["speedUseMultiplier"]??1;
            new StigRoadPolicy(BrakeFeel,YawFeel,SpeedUse);VehicleIdentity=vehicleIdentity;WeatherIdentity=weatherIdentity;
            Receipt=new JObject{["schema"]=1,["adapter"]=StigRoadPolicy.Version,["fileSha256"]=FileSha256,["knowledgeChecksum"]=KnowledgeChecksum,["vehicleSetupIdentity"]=VehicleIdentity,["weatherIdentity"]=WeatherIdentity,["profile"]=k["profile"].DeepClone(),["brakeFeel"]=BrakeFeel,["yawFeel"]=YawFeel,["speedUse"]=SpeedUse,["initialPhysicalStateSha256"]=InitialPhysicalStateSha256,["retainedLearningEnabled"]=false,["transferQualification"]=developerQualifiedTransfer?"Explicit developer starting estimate in a NEW declared car/setup/weather context; may transfer general response across cars. Not measured same-car calibration. Original full track checkpoint stays retained and track-specific corner policy/history is not relabelled or applied to road corners. No newly applied road experiment/learning claim.":"Explicit same-car/setup/weather general-response transfer to an open-route controller. Track corner policy/line/grip history remains retained in seed and is not applied to unrelated road corners. Not evidence that track-specific policy transfers optimally."};
        }
        public static string CanonicalHash(JToken value)=>Hash(Encoding.UTF8.GetBytes(Canonical(value).ToString(Newtonsoft.Json.Formatting.None)));
        public static string Hash(byte[] bytes){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        static JToken Canonical(JToken value){if(value is JObject o){var r=new JObject();var keys=new List<string>();foreach(var p in o.Properties())keys.Add(p.Name);keys.Sort(StringComparer.Ordinal);foreach(var key in keys)r[key]=Canonical(o[key]);return r;}if(value is JArray a){var r=new JArray();foreach(var x in a)r.Add(Canonical(x));return r;}return value.DeepClone();}
    }
}
