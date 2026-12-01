using System;
using System.Collections.Generic;

namespace EarthUnscripted.Generation
{
    [Flags]
    public enum OptionalWorldDetail
    {
        None = 0,
        MappedBarriers = 1,
        RoadSignProps = 2,
        TrafficLightProps = 4,
        JunctionFlares = 8,
        All = MappedBarriers | RoadSignProps | TrafficLightProps | JunctionFlares
    }

    /// <summary>
    /// Immutable generation-on-miss choices. These never hide cached products or
    /// disable source facts, road connectivity, traffic rules or structural safety.
    /// The offline producer can request All independently of the game profile.
    /// </summary>
    public readonly struct OptionalGenerationPolicy
    {
        public const OptionalWorldDetail ControlProps = OptionalWorldDetail.RoadSignProps | OptionalWorldDetail.TrafficLightProps;
        public OptionalWorldDetail Requested { get; }
        public static OptionalGenerationPolicy CompleteOffline => new OptionalGenerationPolicy(OptionalWorldDetail.All);
        public static OptionalGenerationPolicy RealtimeDefaults => new OptionalGenerationPolicy(
            OptionalWorldDetail.MappedBarriers | ControlProps);

        public OptionalGenerationPolicy(OptionalWorldDetail requested)
        {
            if ((requested & ~OptionalWorldDetail.All) != 0) throw new ArgumentOutOfRangeException(nameof(requested));
            Requested = requested;
        }

        public bool Generates(OptionalWorldDetail element) => (Requested & element) == element;
        public bool Runs(GenerationStage stage) => stage.Required || Generates(stage.OptionalDetail);
        public static bool CanReuse(OptionalWorldDetail available, OptionalWorldDetail required) =>
            (available & ~OptionalWorldDetail.All) == 0 && (required & ~OptionalWorldDetail.All) == 0
            && (available & required) == required;

        /// <summary>Bounded superset preference: complete compatible detail first.</summary>
        public static IEnumerable<OptionalWorldDetail> PreferredVariants(OptionalWorldDetail requested, OptionalWorldDetail domain)
        {
            if ((domain & ~OptionalWorldDetail.All) != 0 || (requested & ~domain) != 0)
                throw new ArgumentOutOfRangeException(nameof(requested));
            for (int bits = 4; bits >= 0; bits--)
            for (int value = 0; value <= (int)OptionalWorldDetail.All; value++)
            {
                var candidate = (OptionalWorldDetail)value;
                if ((candidate & ~domain) != 0 || !CanReuse(candidate, requested)) continue;
                int count = 0;
                for (int remaining = value; remaining != 0; remaining >>= 1) count += remaining & 1;
                if (count == bits) yield return candidate;
            }
        }
    }

    public sealed class GenerationStage
    {
        public string Id { get; }
        public string Description { get; }
        public bool Required { get; }
        public OptionalWorldDetail OptionalDetail { get; }
        public IReadOnlyList<string> After { get; }
        internal GenerationStage(string id, string description, OptionalWorldDetail detail, params string[] after)
        {
            Id = id; Description = description; OptionalDetail = detail;
            Required = detail == OptionalWorldDetail.None; After = Array.AsReadOnly(after);
        }
    }

    /// <summary>
    /// Shared dependency order for the game and offline adapter. Junction hull and
    /// flare work may interleave per owner; both precede final ownership/validation.
    /// Sign and signal props are independent siblings, not required traffic logic.
    /// </summary>
    public static class GenerationProcessingOrder
    {
        public static IReadOnlyList<GenerationStage> Stages { get; } = Array.AsReadOnly(new[]
        {
            new GenerationStage("source", "Source facts, context and indexes", OptionalWorldDetail.None),
            new GenerationStage("profiles", "Road width and centre profiles", OptionalWorldDetail.None, "source"),
            new GenerationStage("junction-hulls", "Core connected junction hulls", OptionalWorldDetail.None, "profiles"),
            new GenerationStage("junction-flares", "Optional smooth flare candidates", OptionalWorldDetail.JunctionFlares, "junction-hulls"),
            new GenerationStage("paving-validation", "Final ownership, structural clearance and validation", OptionalWorldDetail.None, "junction-hulls", "junction-flares"),
            new GenerationStage("terrain-roads", "Terrain, roads, bridges, tunnels and required markings", OptionalWorldDetail.None, "paving-validation"),
            new GenerationStage("mapped-barriers", "Optional mapped roadside barriers", OptionalWorldDetail.MappedBarriers, "terrain-roads"),
            new GenerationStage("collision", "Terrain clearance, mesh publication and collision readiness", OptionalWorldDetail.None, "terrain-roads", "mapped-barriers"),
            new GenerationStage("control-markings", "Required control markings and retained traffic facts", OptionalWorldDetail.None, "collision"),
            new GenerationStage("road-sign-props", "Optional road sign props", OptionalWorldDetail.RoadSignProps, "collision"),
            new GenerationStage("traffic-light-props", "Optional mapped traffic light props", OptionalWorldDetail.TrafficLightProps, "collision"),
            new GenerationStage("activation", "Publish only after core readiness", OptionalWorldDetail.None, "control-markings")
        });
    }
}
