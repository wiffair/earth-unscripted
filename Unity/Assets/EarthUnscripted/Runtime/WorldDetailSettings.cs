using System;

namespace EarthUnscripted
{
    public static class WorldDetailSettings
    {
        // Append new options; retain existing serialized enum ordinals.
        public enum Option
        {
            StreetLampProps, StreetLighting, TunnelLighting, AmbientTraffic,
            People, Animals, TyreTracks, Trains, Trees, BuildingFacades,
            SmoothJunctionFlares, OsMapBuildings, MappedRoadsideBarriers,
            RoadSigns, TrafficLightProps
        }

        public static bool Get(PlayerProfile profile, Option option)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            switch (option)
            {
                case Option.SmoothJunctionFlares: return profile.smoothJunctionFlares;
                case Option.OsMapBuildings: return profile.osMapBuildings;
                case Option.MappedRoadsideBarriers: return profile.generateRoadsideBarriers;
                case Option.RoadSigns: return profile.generateRoadSigns;
                case Option.TrafficLightProps: return profile.generateTrafficLightProps;
                case Option.Trees: return profile.treeScenery;
                case Option.BuildingFacades: return profile.buildingFacades;
                case Option.StreetLampProps: return profile.streetLampProps;
                case Option.StreetLighting: return profile.streetLighting;
                case Option.TunnelLighting: return profile.tunnelLighting;
                case Option.AmbientTraffic: return profile.ambientTraffic;
                case Option.People: return profile.peopleScenery;
                case Option.Animals: return profile.animalScenery;
                case Option.TyreTracks: return profile.surfaceTracks;
                case Option.Trains: return profile.simulatedTrains;
                default: throw new ArgumentOutOfRangeException(nameof(option));
            }
        }

        static void Assign(PlayerProfile profile, Option option, bool value)
        {
            switch (option)
            {
                case Option.SmoothJunctionFlares: profile.smoothJunctionFlares = value; break;
                case Option.OsMapBuildings: profile.osMapBuildings = value; break;
                case Option.MappedRoadsideBarriers: profile.generateRoadsideBarriers = value; break;
                case Option.RoadSigns: profile.generateRoadSigns = value; break;
                case Option.TrafficLightProps: profile.generateTrafficLightProps = value; break;
                case Option.Trees: profile.treeScenery = value; break;
                case Option.BuildingFacades: profile.buildingFacades = value; break;
                case Option.StreetLampProps: profile.streetLampProps = value; break;
                case Option.StreetLighting: profile.streetLighting = value; break;
                case Option.TunnelLighting: profile.tunnelLighting = value; break;
                case Option.AmbientTraffic: profile.ambientTraffic = value; break;
                case Option.People: profile.peopleScenery = value; break;
                case Option.Animals: profile.animalScenery = value; break;
                case Option.TyreTracks: profile.surfaceTracks = value; break;
                case Option.Trains: profile.simulatedTrains = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(option));
            }
        }

        // Apply only after a durable save succeeds; restore the previous choice on failure.
        public static bool TrySet(PlayerProfile profile, Option option, bool value)
        {
            bool previous = Get(profile, option);
            if (previous == value) return true;
            Assign(profile, option, value);
            if (profile.Save()) return true;
            Assign(profile, option, previous);
            return false;
        }
    }
}
