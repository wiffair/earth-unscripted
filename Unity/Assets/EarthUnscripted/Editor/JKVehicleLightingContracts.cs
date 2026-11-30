using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
namespace EarthUnscripted.Editor
{
    public static class JKVehicleLightingContracts
    {
        static Color Emission(Material material)=>material.HasProperty("_EmissiveColor")?material.GetColor("_EmissiveColor"):material.HasProperty("_EmissionColor")?material.GetColor("_EmissionColor"):Color.black;
        public static void Run()
        {
            var priorPipeline=UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            if(Environment.GetCommandLineArgs().Contains("-earthLightingStandard"))UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline=null;
            int checks=0;GameObject root=null;var args=Environment.GetCommandLineArgs();string report=args[Array.IndexOf(args,"-earthCandidateReport")+1];
            void Check(bool yes,string message){if(!yes)throw new Exception("JK LIGHTING FAIL "+message);checks++;Debug.Log("JK LIGHTING PASS "+message);}
            try
            {
                Check(VehicleLightingRules.JunctionIndicator(false,80)==0,"ordinary bend is not junction intent");
                Check(VehicleLightingRules.JunctionIndicator(true,-60)==-1&&VehicleLightingRules.JunctionIndicator(true,70)==1&&VehicleLightingRules.JunctionIndicator(true,10)==0,"planned left/right/straight junction intents");
                for(int model=0;model<Core.GarageRules.Catalogue.Length;model++)for(int upgraded=0;upgraded<2;upgraded++)
                {
                    root=new GameObject("JK lights model "+model+" upgrade "+upgraded);var visual=root.AddComponent<CarVisual>();visual.Build(Color.red,true,model,upgraded*2,upgraded*2,upgraded*2);
                    visual.SetAutomaticLights(true);visual.ApplyLighting(.1f);
                    bool road=visual.RoadLightingCapable;
                    Check(visual.SideLightsLit==road&&visual.BeamLit==road,"automatic night capability "+model);
                    Check(road?visual.Headlights.Length==2&&visual.Headlights.All(l=>l&&l.enabled):visual.Headlights.Length==0,"reuse actual paired road beams, single-seater exception "+model);
                    visual.Brake(true);Check(root.GetComponentsInChildren<Renderer>().Any(r=>r.sharedMaterial&&r.sharedMaterial.name.Contains("rear lighting"))||root.GetComponentsInChildren<Renderer>().Any(r=>r.sharedMaterial&&r.sharedMaterial.name.Contains("Brake")),"actual rear brake fitting "+model);
                    Check(root.GetComponentsInChildren<Renderer>().SelectMany(r=>r.sharedMaterials).Any(m=>m&&((m.name.Contains("Brakelight")||m.name.Contains("rear lighting")||m.name=="Brake red")&&Emission(m).r>1)),"actual pipeline rear brake emission "+model);
                    visual.Brake(false);
                    visual.SetSelectedReverse(true);visual.ApplyLighting(.1f);Check(visual.ReverseLampLit==road,"selected reverse capability "+model);visual.SetSelectedReverse(false);Check(!visual.ReverseLampLit,"forward intent clears reverse even before motion "+model);
                    visual.SetIndicatorIntent(-1);visual.ApplyLighting(.1f);Check(visual.LeftSignalLit==road&&!visual.RightSignalLit,"left signal "+model);
                    if(road){var signal=root.GetComponentsInChildren<Renderer>().First(r=>r.name=="Vehicle lamp front signal Left");Check(Emission(signal.sharedMaterial).r>1,"actual amber lens emission "+model);}
                    visual.ApplyLighting(.75f);Check(!visual.LeftSignalLit&&!visual.RightSignalLit,"off half of blink "+model);
                    if(road){var signal=root.GetComponentsInChildren<Renderer>().First(r=>r.name=="Vehicle lamp front signal Left");Check(Emission(signal.sharedMaterial).maxColorComponent==0,"actual amber lens goes dark "+model);}
                    visual.SetHazards(true);visual.ApplyLighting(.1f);Check(visual.LeftSignalLit==road&&visual.RightSignalLit==road,"hazards both sides "+model);
                    visual.SetLightMode(VehicleLightMode.Side);Check(!visual.BeamLit&&visual.SideLightsLit==road,"side without beam "+model);
                    visual.SetLightMode(VehicleLightMode.High);Check(visual.BeamLit==road,"high uses existing beam "+model);
                    visual.SetBeamBudget(false,false);Check(!visual.BeamLit,"traffic beam budget gates real light "+model);visual.SetBeamBudget(true,true);
                    visual.SetPresentationHidden(true);visual.ApplyLighting(.1f);Check(!visual.BeamLit&&!visual.ReverseLampLit&&!visual.LeftSignalLit&&root.GetComponentsInChildren<Renderer>(true).All(r=>!r.enabled),"hidden car suppresses all light presentation "+model);
                    visual.SetPresentationHidden(false);visual.ApplyLighting(.1f);Check(visual.BeamLit==road,"restoration retains requested lights "+model);
                    visual.Brake(false);visual.SetHazards(false);visual.SetIndicatorIntent(0);visual.SetLightMode(VehicleLightMode.Off);Check(!visual.BeamLit&&!visual.SideLightsLit,"explicit off "+model);
                    int materialCount=Resources.FindObjectsOfTypeAll<Material>().Length;
                    for(int i=0;i<1000;i++){visual.Brake(i%2==0);visual.SetSelectedReverse(i%3==0);visual.SetIndicatorIntent(i%3-1);visual.ApplyLighting(i*.05f);}
                    Check(Resources.FindObjectsOfTypeAll<Material>().Length==materialCount,"ordinary transitions allocate no materials "+model);
                    Geometry.ReleaseMeshes(root);UnityEngine.Object.DestroyImmediate(root);root=null;
                }
                File.WriteAllText(report,new Newtonsoft.Json.Linq.JObject{{"status","passed"},{"checks",checks},{"pipeline",GameGraphics.Name},{"scope","Actual production lighting/material states; native image/performance pending"}}.ToString());EditorApplication.Exit(0);
            }
            catch(Exception e){File.WriteAllText(report,new Newtonsoft.Json.Linq.JObject{{"status","failed"},{"checks",checks},{"error",e.ToString()}}.ToString());Debug.LogException(e);EditorApplication.Exit(1);}
            finally{UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline=priorPipeline;if(root)UnityEngine.Object.DestroyImmediate(root);}
        }
    }
}
