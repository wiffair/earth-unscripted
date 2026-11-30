using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>Instantiates validated, engine-independent mesh data. Every instance
    /// owns its meshes/materials, so dents and repainting cannot affect another car.
    /// Four wheel pivots use the same suspension positions as the physical controller.</summary>
    public sealed class VehiclePackAppearance : MonoBehaviour
    {
        readonly List<Material> materials = new List<Material>();
        readonly List<Mesh> deformable = new List<Mesh>();
        readonly List<Vector3[]> originals = new List<Vector3[]>();
        readonly System.Collections.Generic.List<Material> painted=new System.Collections.Generic.List<Material>();
        Texture2D texture;
        Material formula3CompoundMark;
        TextMesh formula3Display;
        VehicleController formula3InstrumentCar;
        float nextInstrumentRefresh;
        string lastInstrumentText;
        public string DashboardReadout=>formula3Display?formula3Display.text:"";
        public Transform[] Wheels { get; private set; }
        public Transform Steering { get; private set; }
        public Transform[] Wipers { get; private set; } = Array.Empty<Transform>();
        public Light[] Headlights {get;private set;}
        public Renderer Body { get; private set; }
        public Vector3 CockpitEye { get; private set; }
        public float CockpitPitchDegrees {get;private set;}
        public float DeformationExtent { get; private set; }
        public static VehiclePackAppearance Create(Transform owner, VehiclePack pack, Color paint, int finish)
        {
            var root = new GameObject("Imported vehicle · " + pack.Settings.Id);
            root.transform.SetParent(owner, false);
            var appearance = root.AddComponent<VehiclePackAppearance>();
            appearance.Build(pack, paint, finish);
            return appearance;
        }
        void Build(VehiclePack pack, Color paint, int finish)
        {
            var settings = pack.Settings;
            bool camper=CamperCockpit.Supports(pack);int removedWindowCaps=0,hollowedInteriorTriangles=0,trimmedWindowReveals=0,openedQuarterlights=0;
            if (settings.Id == "earthunscripted.vw-splittie") gameObject.AddComponent<CamperTailpipeSmoke>();
            var entry = Core.ImportedVehicleCatalogue.Find(settings.Id);
            var metric = entry.Metric;
            // The original close-to-glass eye hid the period dashboard below
            // the 74-degree view. Sit above the actual front seat, behind the rim.
            CockpitEye = new Vector3(settings.CockpitX, settings.CockpitY, camper ? .95f : settings.CockpitZ);
            CockpitPitchDegrees=camper?12:settings.MechanicalProfile==Core.Formula3Reference.Profile?8:0;
            if (pack.TexturePng != null)
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = settings.Id + " texture" };
                if (!ImageConversion.LoadImage(texture, pack.TexturePng, true)) throw new InvalidOperationException("Could not decode the pack texture.");
            }
            foreach (var source in pack.Materials)
            {
                var shared = Geometry.Material("Imported car base", Color.white);
                var material = source.Finish != null ? VehiclePackPaintMaterials.Create(source.Paint ? paint : source.Colour) : source.Paint ? VehiclePaintJobs.Create(shared,paint,0,finish):GameGraphics.Create(shared, _euMaterial => { _euMaterial.name = settings.Id + " material"; _euMaterial.color = source.Colour; });
                if(source.Paint)painted.Add(material);
                material.SetFloat("_Metallic", source.Metal);
                material.SetFloat("_Smoothness", source.Paint && finish == 1 ? .12f : source.Paint && finish == 2 ? .9f : source.Smoothness);
                VehiclePackPaintMaterials.Apply(material, source.Finish);
                if (texture) material.mainTexture = texture;
                // The camper's source glass is an exterior-facing single skin.
                // Keep it opaque from outside and culled from the cabin, across
                // both render pipelines, instead of covering an open aperture.
                if(camper&&source.Colour.b>source.Colour.r*2&&source.Colour.b<.3f)
                {
                    if(material.HasProperty("_Cull"))material.SetFloat("_Cull",2);
                    if(material.HasProperty("_CullMode"))material.SetFloat("_CullMode",2);
                    if(material.HasProperty("_CullModeForward"))material.SetFloat("_CullModeForward",2);
                    if(material.HasProperty("_DoubleSidedEnable"))material.SetFloat("_DoubleSidedEnable",0);
                }
                materials.Add(material);
                // Original F3 pack material 7 is its compound-colour sidewall marking.
                if(settings.MechanicalProfile==Core.Formula3Reference.Profile&&materials.Count==8)formula3CompoundMark=material;
            }
            Wheels = new Transform[4];
            for (int index = 0; index < 4; index++)
            {
                var wheel = new GameObject("Imported wheel " + index).transform;
                wheel.SetParent(transform, false);
                var anchor = metric.Anchor(index);
                wheel.localPosition = new Vector3(anchor.x, metric.RestWheelLocalY(settings.Mass), anchor.z);
                Wheels[index] = wheel;
            }
            if(pack.Wipers!=null)
            {
                Wipers=new Transform[2];
                for(int i=0;i<2;i++)
                {
                    var pivot=new GameObject("Authored pack wiper "+i).transform;pivot.SetParent(transform,false);pivot.localPosition=pack.Wipers.Pivots[i];
                    var travel=pivot.gameObject.AddComponent<WindshieldWiperTravel>();travel.ParkAngle=0;travel.EndAngle=pack.Wipers.SweepDegrees[i];Wipers[i]=pivot;
                }
            }
            Steering = new GameObject("Imported steering wheel").transform;
            Steering.SetParent(transform, false);
            // Steering mesh coordinates are local to this cockpit pivot.
            bool formula3=settings.MechanicalProfile==Core.Formula3Reference.Profile;
            Steering.localPosition = new Vector3(settings.CockpitX, settings.CockpitY - (formula3?.18f:.35f), settings.CockpitZ + (formula3?.28f:.45f));
            if(formula3)
                formula3Display=Geometry.FittedLabel("N 1600\n000 km/h",Steering,new Vector3(0,.014f,-.023f),Quaternion.identity,.092f,.035f,Color.white);
            Headlights=new Light[settings.MechanicalProfile==Core.Formula3Reference.Profile?0:2];
            for(int side=0;side<Headlights.Length;side++)
            {
                var lamp=new GameObject("Imported headlamp "+side);lamp.transform.SetParent(transform,false);
                lamp.transform.localPosition=new Vector3((side==0?-1:1)*settings.BodyWidth*.30f,settings.RoofHeight*.52f,settings.ColliderLength*.5f+.35f);
                if(pack.LampAnchors!=null&&pack.LampAnchors.TryGetValue(side==0?"headLeft":"headRight",out var anchor))lamp.transform.localPosition=anchor;
                var light=lamp.AddComponent<Light>();HeadlightTuning.Configure(light);lamp.transform.localRotation=Quaternion.Euler(HeadlightTuning.DippedPitch,0,0);light.enabled=false;
                Headlights[side]=light;
            }
            foreach (var part in pack.Parts)
            {
                if(camper&&part.Attachment=="steering")continue;
                var adapted=part;
                if(camper){adapted=CamperCockpit.OpenCabin(part,out int removed,out int hollowed,out int reveals,out int quarters);removedWindowCaps+=removed;hollowedInteriorTriangles+=hollowed;trimmedWindowReveals+=reveals;openedQuarterlights+=quarters;}
                Transform parent = part.Attachment.StartsWith("wheel", StringComparison.Ordinal) ? Wheels[part.Attachment[5] - '0'] : part.Attachment.StartsWith("wiper", StringComparison.Ordinal) ? Wipers[part.Attachment[5]-'0'] : part.Attachment == "steering" ? Steering : transform;
                var item = Geometry.Mesh(part.Name, parent, adapted.Vertices, adapted.Triangles, adapted.UV, materials[part.Material], false);
                if (adapted.Normals != null) item.GetComponent<MeshFilter>().sharedMesh.normals = adapted.Normals;
                if (part.Attachment == "body")
                {
                    if (!Body) Body = item.GetComponent<Renderer>();
                    // Only painted panels deform; cage, engine and tyres retain shape.
                    if (pack.Materials[part.Material].Paint)
                    {
                        var mesh = item.GetComponent<MeshFilter>().sharedMesh;
                        deformable.Add(mesh); originals.Add(mesh.vertices);
                    }
                }
            }
            if(camper)CamperCockpit.Build(transform,Steering,removedWindowCaps,hollowedInteriorTriangles,trimmedWindowReveals,openedQuarterlights);
        }
        public bool AuthoredHeadLamps { get; private set; }
        public bool AuthoredFrontSignals { get; private set; }
        public bool AuthoredTailLamps { get; private set; }
        /// <summary>Connect known included-pack lenses by their documented source
        /// part names, never by guessing texture colours or changing pack files.
        /// Other packs retain surface-fitted fallback channels and optional anchors.</summary>
        public void BindRoadLighting(string id, Material head, Material tail, Material left, Material right)
        {
            bool camper = id == "earthunscripted.vw-splittie";
            bool hekla = id == "earthunscripted.hekla-formula-offroad";
            if (!camper && !hekla) return;
            string headName = camper ? "Lamp body" : "Competition headlamp lens";
            var source = transform.Find(headName);
            if (source)
            {
                source.GetComponent<Renderer>().sharedMaterial = head; AuthoredHeadLamps = true;
                var positions = source.GetComponent<MeshFilter>().sharedMesh.vertices;
                for (int side = 0; side < Headlights.Length; side++)
                {
                    var selected = new List<Vector3>();
                    foreach (var point in positions) if ((point.x < 0) == (side == 0)) selected.Add(point);
                    if (selected.Count == 0) continue;
                    var centre = Vector3.zero; foreach (var point in selected) centre += point; centre /= selected.Count;
                    centre.z = float.NegativeInfinity; foreach (var point in selected) centre.z = Mathf.Max(centre.z, point.z);
                    Headlights[side].transform.localPosition = centre + Vector3.forward * .025f;
                }
            }
            if (!camper) return;
            var red = transform.Find("Ruby body");
            if (red) { red.GetComponent<Renderer>().sharedMaterial = tail; AuthoredTailLamps = true; }
            var amber = transform.Find("Amber body");
            if (!amber) return;
            var mesh = amber.GetComponent<MeshFilter>().sharedMesh; var vertices = mesh.vertices; var indices = mesh.triangles;
            for (int side = -1; side <= 1; side += 2)
            {
                var selected = new List<int>();
                for (int index = 0; index < indices.Length; index += 3)
                {
                    float x = (vertices[indices[index]].x + vertices[indices[index + 1]].x + vertices[indices[index + 2]].x) / 3;
                    if ((x < 0 ? -1 : 1) == side) selected.AddRange(new[] { indices[index], indices[index + 1], indices[index + 2] });
                }
                Geometry.Mesh("Vehicle lamp authored front signal " + (side < 0 ? "Left" : "Right"), transform.parent,
                    vertices, selected.ToArray(), mesh.uv, side < 0 ? left : right, false);
            }
            amber.gameObject.SetActive(false); AuthoredFrontSignals = true;
        }
        public void SetPaintJob(int pattern){foreach(var material in painted)material.SetFloat("_PaintJob",pattern);}
        public void SetDirt(float dirt){foreach(var material in painted)material.SetFloat("_Dirt",dirt);}
        public void Dent(Vector3 worldPoint, Vector3 worldNormal, float severity)
        {
            Vector3 point = transform.InverseTransformPoint(worldPoint), normal = transform.InverseTransformDirection(worldNormal);
            DeformationExtent = 0;
            for (int part = 0; part < deformable.Count; part++)
            {
                var mesh = deformable[part];
                using var appearanceWrite = VehiclePopulation.VehiclePopulationHooks.BeforeAppearanceMesh(mesh);
                var positions = mesh.vertices;
                for (int vertex = 0; vertex < positions.Length; vertex++)
                {
                    positions[vertex] = PanelDeformation.Displace(positions[vertex], originals[part][vertex], point, normal, severity);
                    DeformationExtent = Mathf.Max(DeformationExtent, Vector3.Distance(positions[vertex], originals[part][vertex]));
                }
                mesh.vertices = positions; mesh.RecalculateNormals(); mesh.RecalculateBounds();
            }
        }
        public void Repair()
        {
            DeformationExtent = 0;
            for (int part = 0; part < deformable.Count; part++)
            {
                using var appearanceWrite = VehiclePopulation.VehiclePopulationHooks.BeforeAppearanceMesh(deformable[part]);
                deformable[part].vertices = (Vector3[])originals[part].Clone();
                deformable[part].RecalculateNormals(); deformable[part].RecalculateBounds();
            }
        }
        void Update()
        {
            if(!formula3Display||Time.unscaledTime<nextInstrumentRefresh)return;
            if(!formula3InstrumentCar)formula3InstrumentCar=GetComponentInParent<VehicleController>();
            if(!formula3InstrumentCar)return;
            nextInstrumentRefresh=Time.unscaledTime+.1f;
            int gear=formula3InstrumentCar.PhysicalGear;
            string gearText=gear<0?"R":gear==0?"N":gear.ToString();
            string text=gearText+" "+Mathf.RoundToInt(formula3InstrumentCar.PhysicalEngineRpm).ToString("0000")+"\n"+
                Mathf.RoundToInt(formula3InstrumentCar.AbsoluteSpeed*3.6f).ToString("000")+" km/h";
            if(text==lastInstrumentText)return;
            formula3Display.text=lastInstrumentText=text;
        }
        public void SetRaceCompound(Core.RaceCompound compound)
        {
            if(!formula3CompoundMark)return;
            formula3CompoundMark.color=compound==Core.RaceCompound.Soft?new Color(.85f,.03f,.025f):
                compound==Core.RaceCompound.Hard?Color.white:compound==Core.RaceCompound.Intermediate?new Color(.04f,.7f,.12f):
                compound==Core.RaceCompound.Wet?new Color(.04f,.25f,.9f):new Color(.95f,.65f,.025f);
        }
        public void SetWheelsVisible(bool visible)
        {
            foreach(var wheel in Wheels)foreach(var renderer in wheel.GetComponentsInChildren<Renderer>(true))renderer.enabled=visible;
        }
        void OnDestroy()
        {
            foreach (var material in materials) if (material) Destroy(material);
            if (texture) Destroy(texture);
        }
    }
}
