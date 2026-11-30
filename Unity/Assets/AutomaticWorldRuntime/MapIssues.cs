using System;
using System.Linq;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        [Serializable] public sealed class MapIssue
        {
            public string issueCode,stage,scope,disposition,nodeId,wayId,availability,availabilityMeaning;
            public string approachLevelRaw,liftServedLevelsRaw,quality,recipe;
            public string detail;public int anchors,witnessRows;
            public string[] sourceIds;
            public float x,z;
        }
        [Serializable] public sealed class MapIssueArea
        {
            public int tileX,tileZ;
            public string provider;
            public MapIssue[] issues;
        }
        // A report snapshot is explicit and bounded; this does not poll or send
        // telemetry, export raw sources, or read driver/career/credential files.
        public MapIssueArea[] SnapshotMapIssues()=>areas.Values
            .Where(map=>map.mapIssues!=null&&map.mapIssues.Length>0)
            .OrderBy(map=>map.tileX).ThenBy(map=>map.tileZ).Take(32)
            .Select(map=>new MapIssueArea {tileX=map.tileX,tileZ=map.tileZ,
                provider=map.frame?.provider??"unknown",issues=map.mapIssues.Take(256).ToArray()}).ToArray();
        public string MapAvailabilityNotice=>RoadAvailabilityNotice(SnapshotMapIssues());
        public static string RoadAvailabilityNotice(MapIssueArea[] maps)
        {
            var sources=(maps??Array.Empty<MapIssueArea>()).SelectMany(area=>area.issues??Array.Empty<MapIssue>())
                .Where(issue=>issue!=null&&(issue.issueCode=="road-physical-fit"||issue.issueCode=="car-park-physical-fit"||issue.issueCode=="private-underground-access-physical-fit"))
                .SelectMany(issue=>issue.sourceIds??Array.Empty<string>()).Where(id=>!string.IsNullOrEmpty(id)).Distinct().Count();
            if(sources==0)return "";
            return (sources==1?"1 road section is":sources+" road sections are")+
                " temporarily closed in the game.\nThe rest of the map is still loading.\nDetails recorded for investigation.";
        }
    }
}
