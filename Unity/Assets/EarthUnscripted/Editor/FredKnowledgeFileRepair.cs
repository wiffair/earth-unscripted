using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Editor
{
    // Offline repair output only. Reads a backed-up, independently authenticated
    // route checkpoint; never trusts or overwrites a failed portable checksum.
    public static class FredKnowledgeFileRepair
    {
        public static void RunIfRequested()
        {
            string input=Environment.GetEnvironmentVariable("FRED_KNOWLEDGE_REPAIR_INPUT");
            if(string.IsNullOrEmpty(input))return;
            string output=Environment.GetEnvironmentVariable("FRED_KNOWLEDGE_REPAIR_OUTPUT");
            if(string.IsNullOrEmpty(output)||Directory.Exists(output))throw new InvalidDataException("Fresh repair output required");
            var checkpoints=Directory.GetFiles(Path.Combine(input,"DriverKnowledge"),"latest.json",SearchOption.AllDirectories);
            if(checkpoints.Length!=1)throw new InvalidDataException("One authenticated Fred route checkpoint required");
            var original=DriverKnowledgeLibrary.Parse(File.ReadAllText(checkpoints[0]));
            var library=new DriverKnowledgeLibrary(input,(string)original["context"],(string)original["routeFingerprint"],"Fred");
            var checkpoint=library.Load(); // Checks outer digest, driver, route and inner checkpoint.
            var mind=FredDriverMind.Restore((JObject)checkpoint["experientialDriverV1"]);
            var portable=NamedDriverExperience.CreateFredMindEnvelope(mind.Export(false));
            NamedDriverExperience.ReadFredMindEnvelope(DriverKnowledgeLibrary.Parse(portable.ToString()));
            var understanding=new JObject{["schema"]=2,["skill"]=mind.Skill,["naturalAbility"]=mind.NaturalAbility,
                ["experientialDriverV1"]=mind.Export(false),["yawResponseGain"]=checkpoint["yawResponseGain"].DeepClone(),
                ["brakeGain"]=checkpoint["brakeGain"].DeepClone(),["gripMemory"]=checkpoint["gripMemory"].DeepClone()};
            RacingDriverV2.ValidatePortableUnderstanding(understanding);
            var carFiles=Directory.GetFiles(Path.Combine(input,"General"),"*.json").Where(path=>!path.EndsWith("fred-portable-mind-v1.json",StringComparison.Ordinal)).ToArray();
            if(carFiles.Length!=1)throw new InvalidDataException("Single known car snapshot required for this repair");
            var prior=DriverKnowledgeLibrary.Parse(File.ReadAllText(carFiles[0]));string context=(string)prior["vehicleEnvironment"];
            if((string)prior["driver"]!="Fred"||string.IsNullOrEmpty(context)||Path.GetFileNameWithoutExtension(carFiles[0])!=DriverKnowledgeLibrary.Hash(Encoding.UTF8.GetBytes(context)))throw new InvalidDataException("Car context binding failed");
            // The car setup prefix must also be present in the authenticated route context.
            string setup=context.Substring(0,context.LastIndexOf("|racenone",StringComparison.Ordinal)+9);
            if(setup.Length<20||!((string)original["context"]).Contains(setup))throw new InvalidDataException("Checkpoint belongs to another vehicle");
            var general=DriverKnowledgeLibrary.Seal(new JObject{["schema"]=1,["driver"]="Fred",["skill"]=mind.Skill,
                ["naturalAbility"]=mind.NaturalAbility,["vehicleEnvironment"]=context,["understanding"]=understanding,
                ["updatedUtc"]=DateTimeOffset.UtcNow.ToString("O")});
            var parsed=DriverKnowledgeLibrary.Parse(general.ToString());
            if((string)parsed["sha256"]!=DriverKnowledgeLibrary.Digest(parsed))throw new InvalidDataException("Repaired car checksum failed");
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"fred-portable-mind-v1.json"),portable.ToString());
            File.WriteAllText(Path.Combine(output,Path.GetFileName(carFiles[0])),general.ToString());
            File.WriteAllText(Path.Combine(output,"receipt.json"),new JObject{["authenticatedCheckpoint"]=checkpoints[0],
                ["checkpointSha256"]=DriverKnowledgeLibrary.Hash(File.ReadAllBytes(checkpoints[0])),["completedLearningLaps"]=checkpoint["completedLearningLaps"],
                ["skill"]=mind.Skill,["naturalAbility"]=mind.NaturalAbility,["originalsOverwritten"]=false,
                ["scope"]="Regenerated general projections from independently authenticated route checkpoint; original files retained in backup"}.ToString());
        }
    }
}
