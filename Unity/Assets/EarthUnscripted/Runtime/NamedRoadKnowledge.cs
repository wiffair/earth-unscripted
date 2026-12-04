using System.IO;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Route memory shared by developer-road and navigation drivers. Existing
    /// knowledge is always usable, including with learning disabled or frozen.
    /// A session's learning policy gates every observation and write. The caller
    /// holds the named driver's session lease for this object's entire lifetime.
    /// </summary>
    public sealed class NamedRoadKnowledge
    {
        readonly string file;
        public StigRouteMemory Memory
        {
            get;
        }
        public bool LearningAllowed
        {
            get;
        }
        public NamedRoadKnowledge(string name, string context, float lengthMetres, bool requestedLearning)
        {
            LearningAllowed = requestedLearning && !NamedDriverRegistry.Get(name).Frozen;
            file = Path.Combine(NamedDriverRegistry.KnowledgeRoot(name), "RoadContexts", context + ".json");
            Memory = FredRoadPractice.LoadExistingMemory(file, context, lengthMetres, out _);
        }
        public void Observe(float stationMetres)
        {
            if (LearningAllowed)
                Memory.Observe(stationMetres);
        }
        public void LearnRisk(float stationMetres, float speedMetresPerSecond)
        {
            if (LearningAllowed)
                Memory.LearnRisk(stationMetres, speedMetresPerSecond);
        }
        public void RecordObstacle(float stationMetres, Bounds worldBoundsMetres, string obstacleName)
        {
            if (LearningAllowed)
                Memory.Obstacles.Record(stationMetres, worldBoundsMetres, obstacleName);
        }
        /// <summary>Atomic current-memory save. Frozen/no-learning sessions create no files or backups.</summary>
        public void Save()
        {
            if (!LearningAllowed)
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temporary = file + ".pending";
            File.WriteAllText(temporary, Memory.Export().ToString());
            if (File.Exists(file))
                File.Replace(temporary, file, file + ".previous");
            else
                File.Move(temporary, file);
        }
    }
}
