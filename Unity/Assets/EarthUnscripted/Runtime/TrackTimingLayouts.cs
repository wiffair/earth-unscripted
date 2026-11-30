using EarthUnscripted.Core;
using UnityEngine;

namespace EarthUnscripted
{
    public static class TrackTimingLayouts
    {
        public const string SpielbergFingerprint="e7f00033ad163ad308b871d87f96ef68914c09a14e71e1e27008e5389f888c14";
        public const string SpielbergMainFingerprint="ac6bfcd23d9ac5ade7a48f5deea8c90a8879bb23bef1ead80ddaa6ad41518825";
        public const string SpielbergMain12mFingerprint="4f5f29e429ed750df7dacf72797d8fee8cf006042881475facbd0f999896912b";
        public const string FiaMap="https://www.fia.com/system/files/decision-document/2025_austrian_grand_prix_-_event_notes_-_circuit_map_pit_lane_emergency_exit_map_quarantine_zone_red_zones.pdf";
        public static TrackTimingLayout ForCircuit(RoutePath route)
        {
            // Corrected OSM main-way-only source, verified through the native
            // decoder/finalizer. Approximate old T3/T7 geographic apex locations
            // project within .053m/.047m onto this course; no timing-loop survey.
            if(route!=null&&route.IsClosed&&route.Points.Length==1078&&RacingDriverV2.Fingerprint(route)==SpielbergMain12mFingerprint)
                return new TrackTimingLayout(route.Length,SpielbergMain12mFingerprint+"|FIA2025-main-route-12m-apex-projection-v3",1102.7421875,2845.213623046875,
                    "FIA-relative sectors · 12m main-course mapping approximate",
                    "FIA2025 S1 170m beforeT3/S2 60m beforeT7. Previously identified approximate T3/T7 geographic/curvature apex positions projected onto corrected GP main-way route. Native decoder/finalizer4309.105m differs16.895m from published4326m centreline; no scaling. OSM start-role retained, official loop/start alignment and section widths unverified. Six synthetic subdivisions per main sector. Declared constant12m source proxy preserved via preparedWidths=true, preventing generic1.35 inflation; local widths not surveyed. Source: "+FiaMap);
            // Corrected OSM main-way-only source, verified through the native
            // decoder/finalizer. Approximate old T3/T7 geographic apex locations
            // project within .053m/.047m onto this course; no timing-loop survey.
            if(route!=null&&route.IsClosed&&route.Points.Length==1078&&RacingDriverV2.Fingerprint(route)==SpielbergMainFingerprint)
                return new TrackTimingLayout(route.Length,SpielbergMainFingerprint+"|FIA2025-main-route-apex-projection-v2",1102.7421875,2845.213623046875,
                    "Historical main-route diagnostic sectors · widened16.2m",
                    "Historical EA derivative decoded16.2m because preparedWidths was absent; not final currentGP acceptance. FIA2025 S1 170m beforeT3/S2 60m beforeT7. Previously identified approximate T3/T7 geographic/curvature apex positions projected onto corrected GP main-way route. Native decoder/finalizer4309.105m differs16.895m from published4326m centreline; no scaling. OSM start-role retained, official loop/start alignment and section widths unverified. Six synthetic subdivisions per main sector. Source: "+FiaMap);
            // Exact retained game geometry only. No inference from name/length on
            // another layout, reverse course, imported circuit or updated geometry.
            if(route!=null&&route.Region?.id=="download-circuit-proof-spielberg"&&route.IsClosed&&route.Points.Length==1082&&
                route.Points[322]==new Vector3(-752.301f,80.532f,687.071f)&&route.Points[730]==new Vector3(-280.63f,31.939f,230.529f)&&
                RacingDriverV2.Fingerprint(route)==SpielbergFingerprint)
                return new TrackTimingLayout(route.Length,SpielbergFingerprint+"|FIA2025-relative-apex-estimate-v1",route.DistanceAtPoint(322)-170,route.DistanceAtPoint(730)-60,
                    "Legacy hybrid-route diagnostic sectors · not GP",
                    "Historical malformed GP-entry/MotoGP-exit hybrid: retained local diagnostic split positions only, not genuine GP timing boundaries. Original saved lap/sector records remain unchanged. Six subdivisions per main sector are synthetic. Official map for comparison: "+FiaMap);
            return TrackTimingLayout.EqualThirds(route.Length,route.Region?.id??"closed-route");
        }
    }
}
