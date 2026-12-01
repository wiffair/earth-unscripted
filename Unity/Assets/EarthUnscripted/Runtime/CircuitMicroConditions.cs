using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Small, optional physical uncertainty for private circuit practice. Seed+lap
    // define the same field for every observer; no AI-specific friction or impulses.
    // Defaults are game-tuning assumptions, not calibrated meteorology/debris data.
    internal sealed class MicroTrackField
    {
        public const float GustChance = .18f, GravelChance = .08f;
        public const float MaximumGustAcceleration = .03f; // m/s², about0.003g
        public const float MaximumGripReduction = .02f; // peak on a narrow7m patch
        public readonly bool Gust, Gravel;
        public readonly float GustStation, GravelStation, GravelSide, GustDirection;
        public MicroTrackField(uint seed, int lap, float length)
        {
            if (length < 100 || lap < 0) throw new ArgumentException("Finite circuit/lap required");
            uint state = seed ^ ((uint)lap + 1) * 2654435761u;
            Gust = Unit(ref state) < GustChance; Gravel = Unit(ref state) < GravelChance;
            GustStation = 80 + Unit(ref state) * (length - 160);
            GravelStation = 80 + Unit(ref state) * (length - 160);
            GravelSide = (Unit(ref state) * 2 - 1) * 3;
            GustDirection = Unit(ref state) * Mathf.PI * 2;
        }
        static float Unit(ref uint state)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            if (state == 0) state = 0x9e3779b9;
            return (state & 0xffffff) / 16777216f;
        }
        public float WindEnvelope(float source) => Gust ? Mathf.Pow(Mathf.Max(0, 1 - Math.Abs(source - GustStation) / 30), 2) : 0;
        public float GripScale(float source, float lateral)
        {
            if (!Gravel) return 1;
            float along = Mathf.Max(0, 1 - Math.Abs(source - GravelStation) / 3.5f);
            float across = Mathf.Max(0, 1 - Math.Abs(lateral - GravelSide) / .45f);
            return 1 - MaximumGripReduction * along * across;
        }
    }

    public sealed class CircuitMicroConditions : MonoBehaviour
    {
        RoutePath route;
        VehicleController car;
        MicroTrackField field;
        uint seed;
        int lap = -1;
        bool enabledField,quietValidation,showCue;
        bool lapHadDisturbance;
        public void SetQuietValidation(bool quiet){quietValidation=quiet;if(gravelCue)gravelCue.SetActive(!quiet);}
        float source;
        GameObject gravelCue;
        Material gravelMaterial;
        public bool ActiveThisStep { get; private set; }
        public double WindImpulseNs { get; private set; }
        public int GripAffectedWheelSteps { get; private set; }
        public float PeakAppliedForceNewtons { get; private set; }
        public float MinimumGripScale { get; private set; } = 1;
        public void Configure(VehicleController owner, RoutePath circuit, bool enable, uint eventSeed, bool displayCue=true)
        {
            car = owner; route = circuit; enabledField = enable; seed = eventSeed;showCue=displayCue;
            SetLap(0);
        }
        public void SetLap(int completed)
        {
            if (lap == completed) return;
            lapHadDisturbance=false;lap = completed; field = new MicroTrackField(seed, lap, route.Length);
            if (gravelCue) Destroy(gravelCue);
            if (!enabledField || !showCue || !field.Gravel) return;
            // A sparse visible cue. It adds no obstacle collider or cached world geometry.
            gravelCue = new GameObject("Sparse loose grit");
            if (!gravelMaterial)
            {
                gravelMaterial = new Material(Shader.Find("HDRP/Unlit"));
                gravelMaterial.SetColor("_UnlitColor", new Color(.18f, .16f, .13f));
            }
            for (int stone = 0; stone < 12; stone++)
            {
                float station = field.GravelStation - 3 + stone * .5f;
                var right = Vector3.Cross(Vector3.up, route.PlanarForward(station));
                var pebble = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pebble.name = "Loose grit"; var collider=pebble.GetComponent<Collider>(); collider.enabled=false; Destroy(collider);
                pebble.transform.SetParent(gravelCue.transform, false);
                pebble.transform.position = route.At(station) + right * (field.GravelSide + Mathf.Sin(stone * 7) * .3f) + Vector3.up * .025f;
                pebble.transform.localScale = new Vector3(.055f, .035f, .07f);
                pebble.GetComponent<Renderer>().sharedMaterial = gravelMaterial;
                gravelCue.SetActive(!quietValidation);
            }
        }
        // Called by the normal vehicle step, before contact forces. A force at a
        // point creates real translation/yaw; it never writes pose or velocity.
        public void BeginVehicleStep(float dt)
        {
            ActiveThisStep = false;
            if (!enabledField || quietValidation || car.StartLocked || !DeveloperTrackSession.Active || car.NetworkDriven) return;
            source = route.Closest(car.Body.position, out _, out _);
            float envelope = field.WindEnvelope(source);
            if (envelope <= 0 || car.AbsoluteSpeed < 5) return;
            var direction = new Vector3(Mathf.Cos(field.GustDirection), 0, Mathf.Sin(field.GustDirection));
            var force = direction * (car.Body.mass * MicroTrackField.MaximumGustAcceleration * envelope);
            car.Body.AddForceAtPosition(force, car.Body.worldCenterOfMass + car.transform.forward * .35f, ForceMode.Force);
            lapHadDisturbance=true;ActiveThisStep = true; WindImpulseNs += force.magnitude * dt;
            PeakAppliedForceNewtons = Mathf.Max(PeakAppliedForceNewtons, force.magnitude);
        }
        public float WheelGripScale(Vector3 contact)
        {
            if (!enabledField || !DeveloperTrackSession.Active || quietValidation || field == null || !field.Gravel || Math.Abs(source - field.GravelStation) > 15) return 1;
            float station = route.Closest(contact, out _, out _);
            float lateral = Vector3.Dot(contact - route.At(station), Vector3.Cross(Vector3.up, route.PlanarForward(station)));
            float scale = field.GripScale(station, lateral);
            if (scale < .99999f) { lapHadDisturbance=true;ActiveThisStep = true; GripAffectedWheelSteps++; MinimumGripScale = Mathf.Min(MinimumGripScale, scale); }
            return scale;
        }
        // Only a visible patch in the perceived forward view supplies a cue. Gust
        // schedules, exact Mu and off-screen gravel are never revealed to the driver.
        public float VisibleCueRatio(Vector3 perceivedPosition, Vector3 perceivedForward)
        {
            if (!enabledField || !DeveloperTrackSession.Active || quietValidation || field == null || !field.Gravel) return 1;
            var difference = route.At(field.GravelStation) - perceivedPosition;
            if (difference.magnitude > 45 || Vector3.Dot(difference.normalized, perceivedForward) < .85f) return 1;
            return .995f;
        }
        public JObject Export() => new JObject { ["enabled"] = enabledField,["quietValidation"]=quietValidation,["lapHadDisturbance"]=lapHadDisturbance, ["seed"] = seed, ["lapIndex"] = lap,
            ["windImpulseNs"] = WindImpulseNs, ["peakForceNewtons"] = PeakAppliedForceNewtons,
            ["gripAffectedWheelSteps"] = GripAffectedWheelSteps, ["minimumGripScale"] = MinimumGripScale,
            ["gustScheduled"] = field?.Gust ?? false, ["gravelScheduled"] = field?.Gravel ?? false,
            ["scope"] = "Default approximately75% of laps have no scheduled event. Effects are bounded, physical and reproducible; no forced mistakes." };
        public void Deactivate(){enabledField=false;ActiveThisStep=false;if(gravelCue)gravelCue.SetActive(false);Destroy(this);}
        void OnDestroy() { if (gravelCue) Destroy(gravelCue); if (gravelMaterial) Destroy(gravelMaterial); }
    }
}
