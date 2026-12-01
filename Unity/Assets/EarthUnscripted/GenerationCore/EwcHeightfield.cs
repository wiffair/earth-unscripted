using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EarthUnscripted.Generation
{
    public sealed partial class EwcPackageReader
    {
        public const string GameHeightPolicySha256 = "aa5003689771ca528bffb65deaff8b4884f4a9fdc8820ac82a3242d1cc21cd18";

        static EwcHeightfield DecodeHeightfield(JObject payload)
        {
            string schema = (string)payload["schema"], vertical = (string)payload["verticalDatum"];
            bool game = schema == "semantic.terrain-heightfield@3", dutch = schema == "semantic.terrain-heightfield@1";
            Require((string)payload["units"] == "metre" && (string)payload["horizontalCrs"] == (dutch ? "EPSG:28992" : "EPSG:27700")
                && vertical == (game ? "game-common-metres-v1" : dutch ? "EPSG:5709" : "EPSG:5701"), "Terrain frame mismatch");
            Require(payload["axisOrder"]?.ToString(Newtonsoft.Json.Formatting.None) == "[\"easting\",\"northing\",\"height\"]", "Terrain axis order mismatch");
            int width = (int?)payload["width"] ?? 0, height = (int?)payload["height"] ?? 0;
            Require(width > 0 && height > 0 && width <= 4096 && height <= 4096 && (long)width * height <= 4000000, "Terrain sample budget exceeded");
            int count = width * height;
            var values = payload["heightMm"] as JArray;
            Require(values != null && values.Count == count, "Terrain height array length mismatch");
            var bits = Convert.FromBase64String((string)payload["validityBits"] ?? "");
            Require(bits.Length == (count + 7) / 8, "Terrain validity mask length mismatch");
            var decoded = new int?[count];
            for (int i = 0; i < count; i++)
            {
                bool known = (bits[i / 8] & (1 << (i % 8))) != 0;
                Require(known ? values[i].Type == JTokenType.Integer : values[i].Type == JTokenType.Null, "Terrain NoData/mask mismatch");
                if (known) decoded[i] = (int)values[i];
            }
            if (count % 8 != 0) Require((bits[bits.Length - 1] >> (count % 8)) == 0, "Terrain validity padding differs");
            var bounds = payload["bounds"] as JArray; var origin = payload["sampleOrigin"] as JArray; var step = payload["step"] as JArray;
            Require(bounds?.Count == 4 && origin?.Count == 2 && step?.Count == 2, "Terrain grid metadata missing");
            double[] box = bounds.Select(Finite).ToArray(), start = origin.Select(Finite).ToArray(), spacing = step.Select(Finite).ToArray();
            Require(spacing[0] == 1 && spacing[1] == -1 && box[2] - box[0] == width && box[3] - box[1] == height
                && start[0] == box[0] + .5 && start[1] == box[3] - .5, "Terrain metre-grid alignment differs");
            var corrections = new List<(int Index, int Millimetres)>(); var differences = new List<int>();
            if (game)
            {
                Require((bool?)payload["gameHeightEstimate"] == true && (string)payload["gameHeightPolicySha256"] == GameHeightPolicySha256,
                    "Game height policy/reference mismatch");
                var corrected = new HashSet<int>();
                foreach (var row in payload["gameHeightCorrections"] as JArray ?? new JArray())
                {
                    Require(row is JArray entry && entry.Count == 2 && row[0].Type == JTokenType.Integer && row[1].Type == JTokenType.Integer,
                        "Malformed game-height correction");
                    int index = (int)row[0], millimetres = (int)row[1];
                    Require(index >= 0 && index < count && decoded[index].HasValue && Math.Abs((long)millimetres) <= 500 && corrected.Add(index),
                        "Game correction exceeds policy or targets unknown/duplicate sample");
                    corrections.Add((index, millimetres));
                }
                var seen = new HashSet<int>();
                foreach (var value in payload["largeSourceDifferenceCells"] as JArray ?? new JArray())
                {
                    Require(value.Type == JTokenType.Integer, "Malformed large source difference");
                    int index = (int)value;
                    Require(index >= 0 && index < count && decoded[index].HasValue && seen.Add(index), "Invalid large source difference sample");
                    differences.Add(index);
                }
            }
            return new EwcHeightfield(width, height, (string)payload["horizontalCrs"], vertical, start[0], start[1], decoded,
                corrections.ToArray(), differences.ToArray());
        }
    }

    /// <summary>Native row-major metre grid; null stays unknown. No interpolation or datum conversion.</summary>
    public sealed class EwcHeightfield
    {
        public int Width { get; }
        public int Height { get; }
        public string HorizontalCrs { get; }
        public string VerticalDatum { get; }
        public double OriginEasting { get; }
        public double OriginNorthing { get; }
        public IReadOnlyList<int?> HeightMillimetres { get; }
        public IReadOnlyList<(int Index, int Millimetres)> GameCorrections { get; }
        public IReadOnlyList<int> LargeSourceDifferenceCells { get; }
        internal EwcHeightfield(int width, int height, string crs, string vertical, double x, double z, int?[] values,
            (int, int)[] corrections, int[] differences)
        {
            Width = width; Height = height; HorizontalCrs = crs; VerticalDatum = vertical; OriginEasting = x; OriginNorthing = z;
            HeightMillimetres = Array.AsReadOnly(values); GameCorrections = Array.AsReadOnly(corrections);
            LargeSourceDifferenceCells = Array.AsReadOnly(differences);
        }
    }
}
