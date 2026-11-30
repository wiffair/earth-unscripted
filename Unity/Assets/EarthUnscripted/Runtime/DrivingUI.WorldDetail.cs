using UnityEngine;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        string worldDetailNotice = "";
        int worldDetailPage;

        void WorldDetailChoice(int x, int y, WorldDetailSettings.Option option, string label)
        {
            bool previous = WorldDetailSettings.Get(Session.Profile, option);
            bool choice = StateToggle(new Rect(x, y, 600, 32), previous, label, toggle);
            if (choice != previous)
                worldDetailNotice = WorldDetailSettings.TrySet(Session.Profile, option, choice)
                    ? "Saved locally. Generation changes apply on the next world load."
                    : "Could not save; previous choice retained.";
        }

        void DrawWorldDetail()
        {
            MenuGroup("WORLD DETAIL & PERFORMANCE", "Choose world activity and optional generation. Choices are saved to this profile.");
            worldDetailPage = GUI.Toolbar(new Rect(65, 385, 1265, 32), worldDetailPage,
                new[] { "ACTIVITY & LIGHTING", "GENERATION OPTIONS" });
            if (worldDetailPage == 0) DrawWorldActivity();
            else DrawWorldGeneration();
            Text(65, 754, 1260, 38, worldDetailNotice, small);
            GroupBack(21);
        }

        void DrawWorldActivity()
        {
            WorldDetailChoice(65, 435, WorldDetailSettings.Option.StreetLampProps, "Street lamp posts and fittings");
            WorldDetailChoice(65, 480, WorldDetailSettings.Option.StreetLighting, "Street-light illumination at night");
            WorldDetailChoice(65, 525, WorldDetailSettings.Option.TunnelLighting, "Tunnel fittings and illumination");
            WorldDetailChoice(65, 570, WorldDetailSettings.Option.People, "Walking people");
            WorldDetailChoice(65, 615, WorldDetailSettings.Option.Animals, "Sheep and deer");
            WorldDetailChoice(65, 660, WorldDetailSettings.Option.TyreTracks, "Tyre marks");
            WorldDetailChoice(735, 435, WorldDetailSettings.Option.AmbientTraffic, "Other road traffic · next area/load");
            WorldDetailChoice(735, 480, WorldDetailSettings.Option.Trains, "Simulated trains");
            WorldDetailChoice(735, 525, WorldDetailSettings.Option.Trees, "Trees and their optional trunk obstacles");
            WorldDetailChoice(735, 570, WorldDetailSettings.Option.BuildingFacades, "Decorative windows and facade details");
            if (Button(735, 615, 600, "HIGH-DETAIL SCENERY PACKS")) ShowSceneryPacks();
            Text(65, 713, 1260, 35, "Traffic changes apply on the next area/load. Generation controls are on the other tab.", small);
        }

        void DrawWorldGeneration()
        {
            WorldDetailChoice(65, 435, WorldDetailSettings.Option.SmoothJunctionFlares, "Generate smooth junction flares");
            WorldDetailChoice(735, 435, WorldDetailSettings.Option.OsMapBuildings, "Generate using OS Local building data");
            Text(65, 475, 600, 28, "Experimental - may degrade performance.", small);
            Text(735, 475, 595, 28, "Experimental - may degrade performance.", small);
            WorldDetailChoice(65, 520, WorldDetailSettings.Option.MappedRoadsideBarriers, "Generate mapped roadside barriers");
            WorldDetailChoice(735, 520, WorldDetailSettings.Option.RoadSigns, "Generate road sign props");
            WorldDetailChoice(65, 575, WorldDetailSettings.Option.TrafficLightProps, "Generate mapped traffic-light props");
            Text(735, 565, 595, 72, "Core roads, bridge/tunnel structures, required markings and traffic rules stay enabled.", small);
            Text(65, 645, 1260, 65, "These switches control uncached realtime generation. Compatible cached detail remains visible. OS off uses OSM building data on a cache miss.", small);
            Text(65, 713, 1260, 35, "Reload the world to apply. Offline generation can retain all detail independently of these choices.", small);
        }
    }
}
