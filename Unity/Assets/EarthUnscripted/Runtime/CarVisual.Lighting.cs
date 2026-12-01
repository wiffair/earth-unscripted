using UnityEngine;
using System.Linq;
namespace EarthUnscripted
{
    public enum VehicleLightMode { Automatic, Off, Side, Dipped, High }
    public sealed partial class CarVisual
    {
        public VehicleLightMode LightMode {get;private set;}
        public int IndicatorIntent {get;private set;}
        public bool Hazards {get;private set;}
        public bool SideLightsLit {get;private set;}
        public bool ReverseLampLit {get;private set;}
        public bool LeftSignalLit {get;private set;}
        public bool RightSignalLit {get;private set;}
        public bool BeamLit {get;private set;}
        public bool RoadLightingCapable=>singleSeat==null&&!Core.Formula3Reference.IsModel(Model);
        bool selectedReverse,beamsAllowed=true,beamShadows=true,lightingReady;
        int lampBits=-1; Material frontLampMaterial;
        Material sideMaterial,rearMaterial,reverseMaterial,leftMaterial,rightMaterial;
        VehicleController lightingController;
        public void SetLightMode(VehicleLightMode mode){LightMode=(VehicleLightMode)Mathf.Clamp((int)mode,0,4);ApplyLighting(Time.time);}
        public void SetIndicatorIntent(int side){IndicatorIntent=side<0?-1:side>0?1:0;ApplyLighting(Time.time);}
        public void SetHazards(bool on){Hazards=on;ApplyLighting(Time.time);}
        public void SetSelectedReverse(bool selected){selectedReverse=selected;ApplyLighting(Time.time);}
        public void SetBeamBudget(bool allow,bool shadows){beamsAllowed=allow;beamShadows=shadows;ApplyLighting(Time.time);}
        Material LampMaterial(string name,Color colour){var m=GameGraphics.Create(Geometry.Material("Vehicle lamp source",Color.white));m.name=name;m.color=colour;m.enableInstancing=true;VehicleLampEmission.Set(m,Color.black);return m;}
        void Lamp(string name,Vector3 point,Vector3 size,Material material){var lamp=Geometry.Box("Vehicle lamp "+name,transform,point,size,material);lamp.GetComponent<Renderer>().enabled=!PresentationHidden;}
        void InitializeLighting()
        {
            if(lightingReady)return;
            lightingReady=true;lampBits=-1;lightingController=GetComponent<VehicleController>();
            var metric=Core.VehicleDimensions.ForModel(Model);
            rearMaterial=LampMaterial("Per-car rear lighting",new Color(.22f,.005f,.005f));
            if(!RoadLightingCapable){Lamp("race rear rain",new Vector3(0,.52f,-metric.BodyLength*.5f-.015f),new Vector3(.13f,.065f,.035f),rearMaterial);ApplyLighting(Time.time);return;}
            sideMaterial=LampMaterial("Per-car side lighting",Color.white);reverseMaterial=LampMaterial("Per-car reverse lighting",Color.white);
            leftMaterial=LampMaterial("Per-car left signal",new Color(.75f,.25f,.005f));rightMaterial=LampMaterial("Per-car right signal",new Color(.75f,.25f,.005f));
            var pack = VehiclePackLibrary.ForModel(Model);
            // Capture the shell before adding lenses. Wheel/cockpit meshes must not
            // become mounting surfaces, even on packs with unusually shaped bodies.
            var surfaces = GetComponentsInChildren<MeshFilter>().Where(filter =>
            {
                if (Wheels != null && Wheels.Any(wheel => wheel && filter.transform.IsChildOf(wheel))) return false;
                if (packAppearance) return filter.transform.parent == packAppearance.transform;
                if (imported != null)
                {
                    string name = filter.name.StartsWith("Primitive ") ? filter.transform.parent.name : filter.name;
                    return name.StartsWith("Body") && !name.Contains("Window") && !name.Contains("Wind") &&
                        !name.Contains("Mirror") && !name.Contains("Interior") && !name.Contains("Under");
                }
                // The visible front fascia includes the grille over the shell.
                // Fitting behind that trim would hide the dipped-beam lenses.
                return Body && filter.gameObject == Body.gameObject || filter.name == "Grille";
            }).ToArray();
            var fitting = new VehicleLampFitting(transform, surfaces);
            float width = metric.BodyWidth;
            float height = imported != null ? .61f : packAppearance ? Mathf.Clamp(metric.RoofLocalY * .52f, .4f, .95f) : VehicleAppearanceMetrics.ProceduralPoint(Model, new Vector3(0, .67f, 0)).y;
            Vector3 Anchor(string role, Vector3 fallback) => pack?.LampAnchors != null && pack.LampAnchors.TryGetValue(role, out var authored) ? authored : fallback;
            void Fit(string name, string role, Vector3 point, Vector2 size, bool front, Material material)
            {
                var lamp = fitting.Fit(name, Anchor(role, point), size, front, material);
                if (lamp) lamp.GetComponent<Renderer>().enabled = !PresentationHidden;
            }
            // The procedural lamps were flat boxes in the source coordinate frame.
            // Replace them after metric fitting, keeping their existing beam sources.
            bool procedural = imported == null && !packAppearance;
            if (procedural)
            {
                foreach (var renderer in GetComponentsInChildren<Renderer>())
                    if (renderer.name == "LED headlamp" || renderer.name == "Rear lamp") renderer.gameObject.SetActive(false);
                brakeLights = null;
            }
            if (packAppearance) frontLampMaterial = LampMaterial("Per-car head lighting", new Color(.8f, .93f, 1));
            if (packAppearance) packAppearance.BindRoadLighting(pack.Settings.Id, frontLampMaterial, rearMaterial, leftMaterial, rightMaterial);
            bool authoredHead = packAppearance && packAppearance.AuthoredHeadLamps;
            bool authoredFrontSignal = packAppearance && packAppearance.AuthoredFrontSignals;
            bool authoredTail = packAppearance && packAppearance.AuthoredTailLamps;
            float rearHeight = authoredTail ? .74f : imported != null ? .92f : height;
            if (imported != null) imported.BindRearIndicators(leftMaterial, rightMaterial);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                string suffix = sign < 0 ? "Left" : "Right";
                var signal = sign < 0 ? leftMaterial : rightMaterial;
                if (imported == null && !authoredHead)
                    Fit("head " + suffix, "head" + suffix, new Vector3(width * .27f * sign, height, 0), new Vector2(.30f, .05f), true, frontLampMaterial);
                // The main lens already dims to the side-light level. Add a separate
                // fitting only when a pack explicitly authors one, avoiding overlap.
                if (pack?.LampAnchors?.ContainsKey("side" + suffix) == true) Fit("side " + suffix, "side" + suffix, new Vector3(width * .24f * sign, height - .025f, 0), new Vector2(.09f, .035f), true, sideMaterial);
                if (!authoredFrontSignal) Fit("front signal " + suffix, "indicatorFront" + suffix, new Vector3(width * .38f * sign, height - .025f, 0), new Vector2(.10f, .055f), true, signal);
                Fit("reverse " + suffix, "reverse" + suffix, new Vector3(width * (authoredTail ? .30f : .21f) * sign, rearHeight, 0), new Vector2(.09f, .055f), false, reverseMaterial);
                if (imported == null)
                {
                    if (!authoredTail) Fit("tail brake " + suffix, "tail" + suffix, new Vector3(width * .30f * sign, height, 0), new Vector2(.18f, .065f), false, rearMaterial);
                    Fit("rear signal " + suffix, "indicatorRear" + suffix,
                        authoredTail ? new Vector3(.68f * sign, .80f, 0) : new Vector3(width * .40f * sign, rearHeight, 0),
                        authoredTail ? new Vector2(.045f, .04f) : new Vector2(.10f, .06f), false, signal);
                }
            }
            foreach (var filter in GetComponentsInChildren<MeshFilter>())
                if (filter.name.StartsWith("Vehicle lamp ")) lampMeshes[filter.sharedMesh] = filter.sharedMesh.vertices;
            ApplyLighting(Time.time);
        }
        void TickLighting()
        {
            if(lightingController&&!lightingController.Replica)
            {
                selectedReverse=lightingController.PhysicalModelActive?lightingController.PhysicalGear<0:lightingController.Reverse; // transmission intent, never signed road velocity
                var input=lightingController.Input;
                if(input&&input.enabled&&!lightingController.NetworkDriven){LightMode=input.LightingMode;Hazards=input.LightingHazards;if(!input.AutodriveControlOwned)IndicatorIntent=input.LightingIndicator;}
            }
            ApplyLighting(Time.time);
        }
        public void ApplyLighting(float clock)
        {
            if(!lightingReady)return;
            using var appearanceWrite=VehiclePopulation.VehiclePopulationHooks.BeforeAppearancePose(transform);
            bool road=RoadLightingCapable,hidden=PresentationHidden;
            bool side=road&&(LightMode==VehicleLightMode.Automatic?nightLights:LightMode!=VehicleLightMode.Off);
            bool beam=side&&LightMode!=VehicleLightMode.Side&&beamsAllowed&&!hidden;
            bool flash=Mathf.Repeat(clock,1f)<.5f;
            bool left=road&&!hidden&&flash&&(Hazards||IndicatorIntent<0),right=road&&!hidden&&flash&&(Hazards||IndicatorIntent>0);
            bool reverse=road&&!hidden&&selectedReverse;
            bool rear=!hidden&&(road?side||braking:braking||nightLights&&WiperRain>.2f);
            SideLightsLit=side&&!hidden;BeamLit=beam;ReverseLampLit=reverse;LeftSignalLit=left;RightSignalLit=right;
            int bits=(SideLightsLit?1:0)|(beam?2:0)|(braking&&!hidden?4:0)|(reverse?8:0)|(left?16:0)|(right?32:0)|(rear?64:0)|(LightMode==VehicleLightMode.High?128:0)|(beamShadows?256:0);
            if(bits==lampBits)return;lampBits=bits;
            bool brake=braking&&!hidden;
            if(imported!=null)imported.Lights(SideLightsLit,brake,beam ? 2 : SideLightsLit ? .2f : 0);
            if(brakeLights!=null)foreach(var r in brakeLights)if(r)r.sharedMaterial=brake?brakeOn:SideLightsLit?tailOn:brakeOff;
            if(frontLampMaterial)VehicleLampEmission.Set(frontLampMaterial,beam?new Color(1.5f,2,2.4f):SideLightsLit?Color.white*.2f:Color.black);
            VehicleLampEmission.Set(sideMaterial,SideLightsLit?Color.white*.6f:Color.black);
            VehicleLampEmission.Set(rearMaterial,rear?Color.red*(brake?4:.8f):Color.black);
            VehicleLampEmission.Set(reverseMaterial,reverse?Color.white*2:Color.black);
            VehicleLampEmission.Set(leftMaterial,left?new Color(3,1,.01f):Color.black);VehicleLampEmission.Set(rightMaterial,right?new Color(3,1,.01f):Color.black);
            if(Headlights!=null)foreach(var light in Headlights)if(light){light.enabled=beam;HeadlightTuning.ApplyBeam(light,LightMode==VehicleLightMode.High);light.shadows=beamShadows?LightShadows.Soft:LightShadows.None;}
        }
        readonly System.Collections.Generic.Dictionary<Mesh, Vector3[]> lampMeshes = new System.Collections.Generic.Dictionary<Mesh, Vector3[]>();
        // Apply the same local deformation field as the shell, including authored
        // indicator replacements. Repair restores exact original lens geometry.
        void DentLampMeshes(Vector3 point, Vector3 inward, float severity)
        {
            foreach (var entry in lampMeshes)
            {
                using var write = VehiclePopulation.VehiclePopulationHooks.BeforeAppearanceMesh(entry.Key);
                var vertices = entry.Key.vertices;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = PanelDeformation.Displace(vertices[i], entry.Value[i], point, inward, severity);
                entry.Key.vertices = vertices; entry.Key.RecalculateNormals(); entry.Key.RecalculateBounds();
            }
        }
        void RepairLampMeshes()
        {
            foreach (var entry in lampMeshes)
            {
                using var write = VehiclePopulation.VehiclePopulationHooks.BeforeAppearanceMesh(entry.Key);
                entry.Key.vertices = (Vector3[])entry.Value.Clone(); entry.Key.RecalculateNormals(); entry.Key.RecalculateBounds();
            }
        }
        void ReleaseLighting()
        {
            lampMeshes.Clear();
            foreach(var m in new[]{sideMaterial,rearMaterial,reverseMaterial,leftMaterial,rightMaterial,frontLampMaterial})if(m){if(Application.isPlaying)Destroy(m);else DestroyImmediate(m);}
            brakeOff=brakeOn=tailOn=null;
            sideMaterial=rearMaterial=reverseMaterial=leftMaterial=rightMaterial=frontLampMaterial=null;lightingReady=false;lampBits=-1;
        }
    }
}
