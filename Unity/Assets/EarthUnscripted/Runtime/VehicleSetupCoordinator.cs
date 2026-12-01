using System;
using System.Collections.Generic;
using EarthUnscripted.Core;
using UnityEngine;

namespace EarthUnscripted
{
    public enum EngineerDrivingStyle { Normal, EarlierBraking, SmoothInputs }
    public sealed class RaceRadioMessage
    {
        public double SimulationSeconds;
        public RaceRadioSpeaker Speaker;
        public string Text;
    }

    /// <summary>Per-car engineering endpoint. Hardware/cockpit authority lives in
    /// VehicleSetupControls; advice does not bypass it. Human commands and AI
    /// acceptance use the same methods. Pending work is patched onto the current
    /// setup at stationary box service, so unrelated cockpit changes survive.
    /// Message history/telemetry is public for the future player-engineer desk;
    /// speech listening is a separate presentation preference.</summary>
    public sealed partial class VehicleSetupCoordinator : MonoBehaviour
    {
        const float StoppedSpeedMps = .7f;
        const float BoxRadiusMetres = 2.5f;
        const float AdviceIntervalSeconds = 35;
        VehicleController car;
        GameSession session;
        bool ai, watched, freshTyres, serviceLocked;
        string requestCarKey;
        RaceSetup requestedBase;
        RaceSetup requested;
        List<VehicleSetupControl> requestedControls;
        float serviceElapsed, duration, evidenceSeconds, nextAdvice;
        string evidenceKind;
        VehicleSetupControl? recommendation;
        float recommendedValue;
        EngineerDrivingStyle recommendedStyle;
        RacePitCrewCandidate crew;
        int automaticBiasTrials;
        RaceRadioSpeech speech;
        readonly List<RaceRadioMessage> history = new List<RaceRadioMessage>();
        public bool Bound => car && session;
        public bool AiControlled => ai;
        public bool HasPendingWork => requested != null;
        public bool Servicing => serviceLocked;
        public float Remaining => Servicing ? Mathf.Max(0, duration - serviceElapsed) : 0;
        public string Advice { get; private set; }
        public EngineerDrivingStyle DrivingStyle { get; private set; }
        public IReadOnlyList<RaceRadioMessage> History => history;
        public VehicleController ObservedCar => car;
        public RaceSetup PendingSetup => requested?.Clone();
        public string SpeechIssue => speech ? speech.Issue : null;
        public event Action<RaceRadioMessage> Message;

        public void Bind(VehicleController actor, GameSession owner, bool automated, bool isWatched = true)
        {
            if (Bound && (car != actor || session != owner)) throw new InvalidOperationException("Engineering endpoint cannot change car ownership");
            car = actor; session = owner; ai = automated; watched = isWatched;
            if(session.Profile==null)return;
            if (car == session.Car && !speech)
            {
                var audio = new GameObject("Engineer and driver radio"); audio.transform.SetParent(transform, false);
                speech = audio.AddComponent<RaceRadioSpeech>();
            }
            if (!session.Profile.raceRadioPreferencesInitialized)
            {
                session.Profile.raceRadioPreferencesInitialized = true;
                session.Profile.humanEngineerRadio = true;
                session.Profile.engineerRadioVoice = 1; session.Profile.driverRadioVoice = 0;
            }
        }
        void Emit(RaceRadioSpeaker speaker, string text)
        {
            var message = new RaceRadioMessage { SimulationSeconds = Time.fixedTimeAsDouble, Speaker = speaker, Text = text };
            history.Add(message); if (history.Count > 64) history.RemoveAt(0); Message?.Invoke(message);
            if (speech)
            {
                ConfigureSpeech();
                int voice = speaker == RaceRadioSpeaker.Engineer ? session.Profile.engineerRadioVoice : session.Profile.driverRadioVoice;
                speech.Say(speaker, voice == 0 ? RaceRadioVoice.Male : RaceRadioVoice.Female, text);
            }
        }
        void ConfigureSpeech()
        {
            if (!speech || !Bound || session.Profile==null) return;
            speech.SetAudible(watched && (ai ? session.Profile.aiRadioChat : session.Profile.humanEngineerRadio), session.Profile.volume * .85f);
        }
        public void SetRadioListening(bool enabled)
        {
            if(ai)session.Profile.aiRadioChat=enabled;else session.Profile.humanEngineerRadio=enabled;
            session.Profile.Save();ConfigureSpeech();
            if(enabled){Emit(RaceRadioSpeaker.Engineer,"Radio check. I will report balance and temperature changes.");if(ai)Emit(RaceRadioSpeaker.Driver,"Loud and clear.");}
        }
        public void PreviewVoice(RaceRadioSpeaker speaker)
        {
            if(!(ai?session.Profile.aiRadioChat:session.Profile.humanEngineerRadio)){session.Notify("Switch radio on to preview this voice.");return;}
            ConfigureSpeech();
            Emit(speaker, speaker == RaceRadioSpeaker.Engineer ? "Engineer radio check. Tell me how the car feels." : "Driver radio check. I can hear you clearly.");
        }
        public bool DriverCommand(VehicleSetupControl control, float value, out string reason)
        {
            if (!Bound || (session.Network&&session.Network.Active)) { reason = "Local engineering controls are unavailable in this session."; return false; }
            if (!car.TryDriverSetup(control, value, out reason)) return false;
            Emit(RaceRadioSpeaker.Engineer, VehicleSetupControls.Describe(control, Formula3Reference.IsModel(car.SetupSnapshot().model)).Label + " set to " + FormatValue(control, value) + ".");
            if (ai) Emit(RaceRadioSpeaker.Driver, "Confirmed. I will compare the car through the next corners.");
            return true;
        }
        public bool SetDrivingStyle(EngineerDrivingStyle style)
        {
            if (!Bound || !Enum.IsDefined(typeof(EngineerDrivingStyle), style)) return false;
            DrivingStyle = style;
            Emit(RaceRadioSpeaker.Engineer, style == EngineerDrivingStyle.EarlierBraking
                ? "Brake a little earlier. Finish the heavy braking before adding steering."
                : style == EngineerDrivingStyle.SmoothInputs ? "Make the steering and power inputs more progressive."
                : "Return to your normal driving approach and compare the next lap.");
            if (ai) Emit(RaceRadioSpeaker.Driver, style == EngineerDrivingStyle.EarlierBraking
                ? "Understood. Bringing the braking point forward for the next corners."
                : style == EngineerDrivingStyle.SmoothInputs ? "Understood. I will smooth the steering and power application." : "Understood. Normal approach resumed.");
            return true;
        }
        public bool QueueWork(RaceSetup draft, bool replaceTyres, out string reason)
        {
            reason = null;
            if (!Bound || (session.Network&&session.Network.Active) || Servicing || !session.World.IsCircuit || !session.Pits)
            { reason = "Pit work is unavailable in this session."; return false; }
            var snapshot = car.SetupSnapshot(); var baseline = car.ResolvedSetup;
            var controls = VehicleSetupControls.Changes(baseline, draft);
            foreach (var control in controls)
                if (!VehicleSetupControls.TryCommand(snapshot, baseline, control, VehicleSetupControls.Read(draft, control), SetupWorkplace.PitBox, out _, out reason)) return false;
            if (controls.Count == 0 && !replaceTyres) { reason = "No setup changes requested."; return false; }
            requested = draft.Clone(); requestedBase = baseline; requestCarKey = CurrentCarKey; requestedControls = controls; freshTyres = replaceTyres;
            duration = replaceTyres ? 6 : 2;
            foreach (var control in controls) duration = Mathf.Max(duration, VehicleSetupControls.Describe(control, Formula3Reference.IsModel(snapshot.model)).WorkSeconds);
            Emit(RaceRadioSpeaker.Engineer, "Pit work queued. Stop in our box; the crew will make the changes there.");
            if (ai) Emit(RaceRadioSpeaker.Driver, "Understood. I will come in at the next pit entry.");
            return true;
        }
        string CurrentCarKey => car==session.Car?session.DrivenCar.id+"|"+Core.ImportedVehicleCatalogue.IdForModel(car.Metrics.Model):car.GetEntityId().ToString();
        public void CancelWork()
        {
            if (Servicing) return;
            requested = null; requestedControls = null; freshTyres = false;
            Emit(RaceRadioSpeaker.Engineer, "Pit request cancelled. Stay on your normal route.");
        }
        public void ReportHandling(bool frontWillNotTurn,bool highSpeed)
        {
            recommendation=null;recommendedStyle=frontWillNotTurn?EngineerDrivingStyle.EarlierBraking:EngineerDrivingStyle.SmoothInputs;
            var control=frontWillNotTurn?VehicleSetupControl.FrontWing:VehicleSetupControl.RearWing;
            var hardware=VehicleSetupHardware.ForCar(car.SetupSnapshot());
            if(highSpeed&&hardware.Has(control))
            {
                float current=VehicleSetupControls.Read(car.ResolvedSetup,control);
                if(current<.99f){recommendation=control;recommendedValue=Mathf.Min(1,current+.05f);}
                Advice=frontWillNotTurn?"Try a small front-wing increase in the pits. It can help fast-corner turn-in, with a drag cost. Compare one change at a time."
                    :"Try a small rear-wing increase in the pits. It can steady fast corners, with a drag cost. Compare the next stint.";
            }
            else Advice=frontWillNotTurn?"Brake earlier and finish the heavy braking before turning. Then use a wider entry and let the car reach the apex."
                :"Use more progressive steering and power. Give the rear tyres time to settle before asking for full throttle.";
            Emit(RaceRadioSpeaker.Engineer,Advice);
            if(ai)
            {
                float speed=car.AbsoluteSpeed;float expected=speed*Mathf.Tan(car.Steering*Mathf.Deg2Rad)/car.Metrics.Wheelbase;
                Vector3 velocity=car.Body.rotation*Vector3.forward;float beta=speed>1?Vector3.SignedAngle(velocity,car.Body.linearVelocity,Vector3.up)*Mathf.Deg2Rad:0;
                bool felt=frontWillNotTurn?speed>8&&Mathf.Abs(expected)>.15f&&Mathf.Abs(car.Body.angularVelocity.y)<Mathf.Abs(expected)*.7f:Mathf.Abs(beta)>.12f;
                Emit(RaceRadioSpeaker.Driver,felt?(frontWillNotTurn?"Yes, the front is pushing wide as I add lock.":"Yes, I can feel the rear moving."):"I have not felt that consistently. I will compare the next corners.");
            }
        }
        public bool AcceptAdvice(out string reason)
        {
            reason = null;
            if(string.IsNullOrEmpty(Advice)){reason="No current recommendation.";return false;}
            if (recommendation.HasValue)
            {
                var control = recommendation.Value;
                var hardware = VehicleSetupHardware.ForCar(car.SetupSnapshot());
                if (hardware.InCockpit(control)) return DriverCommand(control, recommendedValue, out reason);
                var draft = car.ResolvedSetup;
                if (!VehicleSetupControls.TryCommand(car.SetupSnapshot(), draft, control, recommendedValue, SetupWorkplace.PitBox, out var next, out reason)) return false;
                return QueueWork(next, false, out reason);
            }
            return SetDrivingStyle(recommendedStyle);
        }
        public static string FormatValue(VehicleSetupControl control, float value)
        {
            if (control == VehicleSetupControl.Compound) return new[]{"Summer","All-season","Winter","Soft","Medium","Hard"}[(int)value];
            if (control == VehicleSetupControl.Tread) return new[]{"Road","Slick","Intermediate","Wet","All-terrain"}[(int)value];
            if (control == VehicleSetupControl.FrontWing || control == VehicleSetupControl.RearWing || control == VehicleSetupControl.BrakeBias || control == VehicleSetupControl.EngineCooling || control == VehicleSetupControl.BrakeCooling)
                return (value * 100).ToString("0.#") + " percent";
            return value.ToString("0.##");
        }
        void Update() { ConfigureSpeech(); }
        void FixedUpdate()
        {
            if (!Bound || session.Menu || !car.PhysicalModelActive || car.Replica) return;
            if(requested!=null&&requestCarKey!=CurrentCarKey){requested=null;requestedControls=null;serviceLocked=false;car.StartLocked=false;Emit(RaceRadioSpeaker.Engineer,"Pit request cancelled because the car changed.");}
            Service(Time.fixedDeltaTime);
            AcceptAiAdviceIfSettled();
            if (!Servicing && session.World.IsCircuit) ObserveAdvice(Time.fixedDeltaTime);
        }
        void Service(float dt)
        {
            bool atBox = session.Pits && Vector3.Distance(car.Body.position, session.Pits.Bay) < BoxRadiusMetres;
            bool stopped = car.AbsoluteSpeed < StoppedSpeedMps;
            if(requested==null&&!Servicing&&atBox&&stopped&&car.Damage>.1f)
            {requested=car.ResolvedSetup;requestedBase=requested.Clone();requestedControls=new List<VehicleSetupControl>();requestCarKey=CurrentCarKey;duration=6;freshTyres=false;}
            if (requested != null && !Servicing && atBox && stopped)
            {
                serviceLocked = true; serviceElapsed = 0; car.StartLocked = true;
                Emit(RaceRadioSpeaker.Engineer, "Car stopped in the box. Crew working; hold position.");
                session.Racing?.Lap?.Invalidate("Pit service used");
                if (!crew)
                {
                    crew = new GameObject("Setup pit crew").AddComponent<RacePitCrewCandidate>();
                    crew.transform.SetParent(transform, true);
                    crew.Build(car.Metrics.Track, car.Metrics.Wheelbase, car.Metrics.Radius, car.Metrics.TyreWidth);
                }
            }
            if (!Servicing) return;
            if (!atBox || !stopped)
            {
                serviceLocked = false; car.StartLocked = false;
                Emit(RaceRadioSpeaker.Engineer, "Service interrupted. No setup was fitted.");
                return;
            }
            serviceElapsed += dt;
            if (crew)
            {
                crew.transform.SetPositionAndRotation(new Vector3(car.Body.position.x, session.Pits.Bay.y, car.Body.position.z), car.Body.rotation);
                bool tyreWork=freshTyres||requestedControls.Contains(VehicleSetupControl.Compound)||requestedControls.Contains(VehicleSetupControl.Tread);
                crew.TyreWork=tyreWork;
                float animationSeconds = serviceElapsed / duration * 6;
                car.Visual?.SetRaceWheelsVisible(!tyreWork||animationSeconds<2.6f||animationSeconds>=3.6f);
                crew.Pose(animationSeconds < 1.5f ? RacePitPhase.BringTyres : animationSeconds < 3 ? RacePitPhase.RemoveWheels : animationSeconds < 4.5f ? RacePitPhase.FitWheels : RacePitPhase.ReturnOldTyres, animationSeconds);
                crew.gameObject.SetActive(true);
            }
            if (serviceElapsed < duration) return;
            var merged = car.ResolvedSetup;
            foreach (var control in requestedControls)
            {
                bool cockpit=VehicleSetupHardware.ForCar(car.SetupSnapshot()).InCockpit(control);
                if(cockpit&&Mathf.Abs(VehicleSetupControls.Read(merged,control)-VehicleSetupControls.Read(requestedBase,control))>.00001f)continue;
                VehicleSetupControls.Write(merged, control, VehicleSetupControls.Read(requested, control));
            }
            bool fitted = session.CommitCrewSetup(car,merged,freshTyres,out string reason);
            if (fitted)
            {
                car.RepairPracticeDamageOnly();
                if(car==session.Car)session.SyncActiveCondition();
                automaticBiasTrials=0;
                Emit(RaceRadioSpeaker.Engineer, "Changes complete. Clear to leave the box; build tyre grip progressively.");
                if (ai) Emit(RaceRadioSpeaker.Driver, "Confirmed. I will report the balance after the next corners.");
            }
            else Emit(RaceRadioSpeaker.Engineer, "Setup was not fitted. " + reason);
            requested = null; requestedControls = null; freshTyres = false;
            serviceLocked = false; car.StartLocked = false;car.Visual?.SetRaceWheelsVisible(true);
            if (crew) crew.gameObject.SetActive(false);
        }
        void ObserveAdvice(float dt)
        {
            if (car.AbsoluteSpeed < 8 || car.StartLocked) { evidenceSeconds = 0; return; }
            bool frontLock = car.WheelGrounded[1]&&car.WheelGrounded[3]&&(car.PhysicalLongitudinalSlip[1] < -.18f || car.PhysicalLongitudinalSlip[3] < -.18f);
            bool rearLock = car.WheelGrounded[0]&&car.WheelGrounded[2]&&(car.PhysicalLongitudinalSlip[0] < -.18f || car.PhysicalLongitudinalSlip[2] < -.18f);
            bool braking = car.Braking;
            string kind = car.EngineTemperatureC > 120 ? "engine-hot" : car.MaximumBrakeTemperatureC > (car.IsRacingHardware ? 950 : 500) ? "brakes-hot"
                : braking && frontLock ? "front-lock" : braking && rearLock ? "rear-lock" : null;
            if (kind == null || kind != evidenceKind) { evidenceSeconds = 0; evidenceKind = kind; }
            if (kind != null) evidenceSeconds += dt;
            if (evidenceSeconds < .65f || Time.time < nextAdvice) return;
            nextAdvice = Time.time + AdviceIntervalSeconds;
            recommendation = null; recommendedStyle = EngineerDrivingStyle.EarlierBraking;
            var setup = car.ResolvedSetup; var hardware = VehicleSetupHardware.ForCar(car.SetupSnapshot());
            if (kind == "engine-hot" || kind == "brakes-hot")
            {
                var control = kind == "engine-hot" ? VehicleSetupControl.EngineCooling : VehicleSetupControl.BrakeCooling;
                float current = VehicleSetupControls.Read(setup, control);
                Advice = kind == "engine-hot" ? "Engine temperature is high. Lift on the straights; consider opening the radiator in the pits." : "Brake temperatures are high. Brake earlier and consider more duct opening in the pits.";
                if (hardware.Has(control) && current < .99f) { recommendation = control; recommendedValue = Mathf.Min(1, current + .1f); }
            }
            else
            {
                Advice = kind == "front-lock" ? "The fronts are locking. Brake earlier, release the pedal as you turn, and consider a little less front bias." : "The rears are locking under braking. Try a little more front brake bias.";
                if (hardware.InCockpit(VehicleSetupControl.BrakeBias))
                { recommendation = VehicleSetupControl.BrakeBias; recommendedValue = Mathf.Clamp(setup.brakeBias + (kind == "front-lock" ? -.005f : .005f), .48f, .65f); }
            }
            Emit(RaceRadioSpeaker.Engineer, Advice);
            if (ai)
            {
                Emit(RaceRadioSpeaker.Driver, kind == "front-lock" ? "Yes, the fronts are locking as I brake." : kind == "rear-lock" ? "The rear is moving around under braking." : "Confirmed. The temperature is rising.");
                // Acceptance is a driving policy, independent of audible chat.
                // Cockpit changes wait for a straight, unbraked moment below.
            }
        }
        public void AcceptAiAdviceIfSettled()
        {
            if (!ai || string.IsNullOrEmpty(Advice) || car.Braking || Mathf.Abs(car.Steering) > 3 || car.AbsoluteSpeed < 5) return;
            if(HasPendingWork)return;
            if(recommendation==VehicleSetupControl.BrakeBias&&automaticBiasTrials>=1){SetDrivingStyle(EngineerDrivingStyle.EarlierBraking);Advice=null;recommendation=null;return;}
            bool biasTrial=recommendation==VehicleSetupControl.BrakeBias;
            if(AcceptAdvice(out _)){if(biasTrial)automaticBiasTrials++;Advice = null; recommendation = null;}
        }
        void OnDestroy()
        {
            if (serviceLocked && car){car.StartLocked = false;car.Visual?.SetRaceWheelsVisible(true);}
            if (crew) Destroy(crew.gameObject);
        }
    }
}
