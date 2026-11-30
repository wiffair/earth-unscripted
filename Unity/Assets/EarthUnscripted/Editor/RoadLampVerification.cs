using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    /// <summary>Exercises every included road appearance, actual emitting materials,
    /// independent flashing channels, reverse intent, body mount gap and rebuild ownership.</summary>
    public static class RoadLampVerification
    {
        static int checks;
        static void Need(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
        static Color Emission(Material material) => material.GetColor(material.HasProperty("_EmissiveColor") ? "_EmissiveColor" : "_EmissionColor");
        static MeshFilter[] Surfaces(CarVisual car) => car.GetComponentsInChildren<MeshFilter>().Where(f =>
        {
            if (f.name.StartsWith("Vehicle lamp ")) return false;
            if (car.Wheels.Any(w => w && f.transform.IsChildOf(w))) return false;
            if (VehiclePackLibrary.ForModel(car.Model) != null) return f.transform.parent.GetComponent<VehiclePackAppearance>();
            if (!car.ImportedAppearance) return f.gameObject == car.Body.gameObject || f.name == "Grille";
            string n = f.name.StartsWith("Primitive ") ? f.transform.parent.name : f.name;
            return n.StartsWith("Body") && !n.Contains("Window") && !n.Contains("Wind") && !n.Contains("Mirror") && !n.Contains("Interior") && !n.Contains("Under");
        }).ToArray();
        public static void Run()
        {
            string output = Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT");
            try
            {
                VehiclePackLibrary.Initialize(Path.Combine(Path.GetDirectoryName(output), "isolated-library"), Path.Combine(Application.streamingAssetsPath, "VehiclePacks"));
                var rows = new JArray();
                for (int model = 0; model < Core.GarageRules.Catalogue.Length; model++)
                for (int cockpit = 0; cockpit < (model == 0 ? 2 : 1); cockpit++)
                {
                    if (model == 3 || Core.Formula3Reference.IsModel(model)) continue;
                    var root = new GameObject("Lamp verification");
                    var car = root.AddComponent<CarVisual>(); car.Build(Color.blue, cockpit == 1, model);
                    Need(car.RoadLightingCapable, "Road capability");
                    var lamps = car.GetComponentsInChildren<MeshRenderer>().Where(r => (r.name.StartsWith("Vehicle lamp ") || r.name == "Lamp body" || r.name == "Ruby body" || r.name == "Competition headlamp lens")).ToArray();
                    Need(lamps.Length >= 6, "Missing lamps " + model);
                    var fitting = new VehicleLampFitting(root.transform, Surfaces(car));
                    float worstGap = 0, worstFaceGap = 0; int mountedVertices = 0;
                    foreach (var lamp in lamps)
                    {
                        if (lamp.name.Contains("authored") || !lamp.name.StartsWith("Vehicle lamp ")) continue;
                        var mesh = lamp.GetComponent<MeshFilter>().sharedMesh;
                        bool front = lamp.name.Contains("head ") || lamp.name.Contains("side ") || lamp.name.Contains("front signal");
                        foreach (var point in mesh.vertices)
                        {
                            Need(fitting.Surface(point.x, point.y, front, out float bodyZ), "Unsupported lens " + model + " " + lamp.name);
                            float gap = Mathf.Abs(point.z - bodyZ); worstGap = Mathf.Max(worstGap, gap);
                            Need(Mathf.Abs(gap - VehicleLampFitting.LensClearance) < .0001f, "Floating lens " + model + " " + lamp.name + " gap=" + gap); mountedVertices++;
                        }
                        var positions = mesh.vertices; var faces = mesh.triangles;
                        for (int index = 0; index < faces.Length; index += 3)
                        {
                            var centre = (positions[faces[index]] + positions[faces[index + 1]] + positions[faces[index + 2]]) / 3;
                            Need(fitting.Surface(centre.x, centre.y, front, out float bodyZ), "Unsupported lens face " + model + " " + lamp.name);
                            float gap = (centre.z - bodyZ) * (front ? 1 : -1);
                            worstFaceGap = Mathf.Max(worstFaceGap, Mathf.Abs(gap));
                            Need(gap >= -.002f && gap < .015f, "Lens face bridges body " + model + " " + lamp.name + " gap=" + gap);
                        }
                    }
                    car.SetLightMode(VehicleLightMode.Off); car.SetAutomaticLights(false); car.Brake(false); car.SetSelectedReverse(false); car.SetIndicatorIntent(0); car.SetHazards(false); car.ApplyLighting(.25f);
                    Need(!car.SideLightsLit && !car.BeamLit && !car.ReverseLampLit, "Off state");
                    foreach (var lamp in lamps)
                    {
                        Need(Emission(lamp.sharedMaterial).maxColorComponent < .001f, "Off lens still emitting");
                        if (lamp.sharedMaterial.HasProperty("_EmissiveExposureWeight")) Need(lamp.sharedMaterial.GetFloat("_EmissiveExposureWeight") == 0, "HD lamp exposure compensation");
                    }
                    car.SetIndicatorIntent(-1); car.ApplyLighting(.25f);
                    Need(car.LeftSignalLit && !car.RightSignalLit, "Left signal isolation");
                    foreach (var lamp in lamps.Where(r => r.name.Contains("signal"))) Need((Emission(lamp.sharedMaterial).maxColorComponent > 1) == lamp.name.EndsWith("Left"), "Actual left lens material");
                    car.ApplyLighting(.75f); Need(!car.LeftSignalLit && !car.RightSignalLit, "Indicator dark half");
                    car.SetIndicatorIntent(1); car.ApplyLighting(.25f); Need(!car.LeftSignalLit && car.RightSignalLit, "Right signal isolation");
                    car.SetHazards(true); car.ApplyLighting(.25f); Need(car.LeftSignalLit && car.RightSignalLit, "Hazards lit");
                    car.ApplyLighting(.75f); Need(!car.LeftSignalLit && !car.RightSignalLit, "Hazards dark");
                    car.SetHazards(false); car.SetIndicatorIntent(0); car.SetLightMode(VehicleLightMode.Side); car.ApplyLighting(.25f);
                    Need(car.SideLightsLit && !car.BeamLit && car.Headlights.All(l => !l.enabled), "Sidelights only");
                    var tail = lamps.FirstOrDefault(r => r.name.Contains("tail brake") || r.name == "Ruby body");
                    float tailEmission = tail ? Emission(tail.sharedMaterial).maxColorComponent : 0;
                    car.Brake(true); car.ApplyLighting(.25f); if (tail) Need(Emission(tail.sharedMaterial).maxColorComponent > tailEmission * 3, "Brake brighter than tail");
                    car.SetSelectedReverse(true); car.ApplyLighting(.25f); Need(car.ReverseLampLit, "Selected reverse");
                    Need(lamps.Where(r => r.name.Contains("reverse")).All(r => Emission(r.sharedMaterial).maxColorComponent > 1), "Reverse lens emission");
                    car.SetLightMode(VehicleLightMode.Dipped); car.ApplyLighting(.25f); Need(car.BeamLit && car.Headlights.All(l => l.enabled), "Dipped beam");
                    car.SetLightMode(VehicleLightMode.High); car.ApplyLighting(.25f); Need(car.BeamLit && car.Headlights.All(l => l.enabled), "High beam");
                    car.SetPresentationHidden(true); car.ApplyLighting(.25f); Need(!car.SideLightsLit && !car.ReverseLampLit && !car.BeamLit && !car.LeftSignalLit && !car.RightSignalLit, "Hidden lighting");
                    car.SetPresentationHidden(false); car.SetLightMode(VehicleLightMode.Automatic); car.SetAutomaticLights(false); car.ApplyLighting(.25f); Need(!car.BeamLit, "Automatic day");
                    car.SetAutomaticLights(true); car.ApplyLighting(.25f); Need(car.BeamLit, "Automatic night");
                    var original = lamps.ToDictionary(l => l.GetComponent<MeshFilter>().sharedMesh, l => l.GetComponent<MeshFilter>().sharedMesh.vertices);
                    car.Dent(root.transform.TransformPoint(new Vector3(.5f,.65f,2)),30,Vector3.back);
                    car.Repair();
                    foreach (var entry in original) Need(entry.Key.vertices.SequenceEqual(entry.Value), "Lens repair exact");
                    rows.Add(new JObject { ["model"] = model, ["name"] = Core.GarageRules.Catalogue[model].Name, ["importedBrook"] = car.ImportedAppearance, ["lenses"] = lamps.Length, ["mountVertices"] = mountedVertices, ["maximumGapMetres"] = worstGap, ["maximumFaceGapMetres"] = worstFaceGap });
                    UnityEngine.Object.DestroyImmediate(root);
                }
                Directory.CreateDirectory(output);
                File.WriteAllText(output + "-lamp-checks.json", new JObject { ["passed"] = true, ["checks"] = checks, ["appearances"] = rows }.ToString());
                var settings = new ScriptCompilationSettings { target = BuildTarget.StandaloneOSX, group = BuildTargetGroup.Standalone, subtarget = (int)StandaloneBuildSubtarget.Player, options = ScriptCompilationOptions.None };
                var compiled = PlayerBuildInterface.CompilePlayerScripts(settings, output);
                Need(File.Exists(Path.Combine(output, "Assembly-CSharp.dll")), "Player assembly");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);File.WriteAllText(output + "-failure.json", new JObject { ["passed"] = false, ["checks"] = checks, ["error"] = error.ToString() }.ToString());EditorApplication.Exit(1);
            }
        }
    }
}
