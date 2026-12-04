using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using EarthUnscripted.Packs;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted.Editor
{
    /// <summary>Actual InputSystem dispatch and save compatibility checks; never opens an owner session.</summary>
    public static class Beta35MenuVerification
    {
        static string Output
        {
            get
            {
                var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthUnscriptedMenuOutput");
                if(at<0||at+1>=args.Length)throw new InvalidOperationException("Fresh menu verification output is required");
                string path=Path.GetFullPath(args[at+1]);
                if(!path.StartsWith("/private/tmp/EarthUnscripted-Beta35-MenuRevamp/",StringComparison.Ordinal))throw new InvalidOperationException("Registered Beta35 task output required");
                return path;
            }
        }
        static int checks;
        static void Require(bool condition,string message)
        {checks++;if(!condition)throw new InvalidOperationException(message);}
        public static void Run()
        {
            if(Directory.Exists(Output))throw new IOException("Verification output already exists; retain prior evidence");
            Directory.CreateDirectory(Output);
            var result=new JObject{["scope"]="Inactive actual Unity input and profile tests; native driving and visual acceptance remain separate.",["status"]="running"};
            int code=1;GameObject root=null;Gamepad pad=null;Keyboard keyboard=null;Joystick joystick=null;
            string originalPath=PlayerProfile.StorageOverride;
            var priorProfile=ControllerBindings.CurrentProfile;
            var priorPad=Gamepad.current;var priorKeyboard=Keyboard.current;
            object manager=null;PropertyInfo playerUpdates=null;bool priorUpdates=false;
            try
            {
                Require(!Application.isPlaying&&!UnityEngine.Object.FindAnyObjectByType<GameSession>(),"No live game session may be present");
                var capabilities = new System.Collections.Generic.Dictionary<string, int> { { "circuit-layout", 1 } };
                Require(new PackEngineSupport(ProductIdentity.Version, capabilities).EngineVersion == new Version(0, 24, 1),
                    "Actual beta release version supplies its numeric pack-reader API version");
                Require(new PackEngineSupport("0.25.0-beta.1+menu.7", capabilities).EngineVersion == new Version(0, 25, 0),
                    "Release and build labels do not alter numeric reader capabilities");
                foreach (string invalid in new[] { "", "0.24", "0.24.1-", "0.24.1+", "0.24.1-beta..35", "01.24.1-beta.35", "0.24.1-beta.35/" })
                {
                    bool refused = false;
                    try { new PackEngineSupport(invalid, capabilities); }
                    catch (InvalidDataException) { refused = true; }
                    Require(refused, "Malformed runtime version is refused: " + invalid);
                }
                bool manifestBetaRefused = false;
                try { WorldPackPolicy.EngineVersion(ProductIdentity.Version); }
                catch (InvalidDataException) { manifestBetaRefused = true; }
                Require(manifestBetaRefused, "Manifest minimum-engine versions remain strict numeric major.minor.patch");
                foreach(var page in MenuPageCatalogue.Pages)
                {
                    Require(MenuPageCatalogue.Breadcrumb(page.Id).StartsWith("Home",StringComparison.Ordinal),"Every page has an acyclic path to Home: "+page.Title);
                    Require(MenuPageCatalogue.Get(page.Parent)!=null,"Every parent exists: "+page.Title);
                }
                foreach(int page in new[]{23,34,39,44})Require(MenuPageCatalogue.Get(page).Parent==37,"All controller setup pages belong to Controllers");
                Require(MenuPageCatalogue.Get(37).Parent==21,"Controllers belongs to Settings");
                var managerField=typeof(InputSystem).GetField("s_Manager",BindingFlags.NonPublic|BindingFlags.Static);
                manager=managerField.GetValue(null);playerUpdates=manager.GetType().GetProperty("runPlayerUpdatesInEditMode",BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance);
                Require(playerUpdates!=null,"Installed input package supports isolated player update tests");
                priorUpdates=(bool)playerUpdates.GetValue(manager);playerUpdates.SetValue(manager,true);
                pad=InputSystem.AddDevice<Gamepad>("Beta35TestPad");keyboard=InputSystem.AddDevice<Keyboard>("Beta35TestKeyboard");
                root=new GameObject("Beta35 owned input fixture");var input=root.AddComponent<DriverInput>();
                input.VerificationInput=true;input.VerificationPad=pad;input.VerificationKeyboard=keyboard;
                var profile=new PlayerProfile{credits=4321,careerName="Beta35 synthetic career",developerMenuEnabled=true};
                input.Profile=profile;string car=profile.garage.Active.id;profile.garage.Active.engine=2;profile.rewardedEvents.Add("beta35-retained-event");
                var update=typeof(DriverInput).GetMethod("Update",BindingFlags.NonPublic|BindingFlags.Instance);
                void Frame(GamepadState state,params Key[] keys)
                {InputSystem.QueueStateEvent(pad,state);InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));InputSystem.Update();update.Invoke(input,null);}
                Frame(new GamepadState());
                Frame(new GamepadState().WithButton(GamepadButton.East));Require(input.Horn,"Default controller horn reaches ordinary DriverInput");
                ControllerBindings.Set(profile,"horn","<Gamepad>/dpad/left");Frame(new GamepadState());
                Frame(new GamepadState().WithButton(GamepadButton.East));Require(!input.Horn,"Old horn button stops firing after reassignment");
                Frame(new GamepadState().WithButton(GamepadButton.DpadLeft));Require(input.Horn,"Remapped horn reaches ordinary DriverInput");
                ControllerBindings.Set(profile,"horn","");Frame(new GamepadState(),Key.H);Require(input.Horn,"Keyboard horn remains a recovery path when controller action is unbound");
                profile.transmissionMode=1;Frame(new GamepadState());Frame(new GamepadState().WithButton(GamepadButton.RightShoulder));
                Require(input.SelectedGear==1&&!input.CameraPressed,"Semi-auto shift does not also cycle the camera");
                profile.transmissionMode=0;Frame(new GamepadState());Frame(new GamepadState().WithButton(GamepadButton.RightShoulder));
                Require(input.CameraPressed,"Automatic mode retains camera button");
                ControllerBindings.Set(profile,"menuConfirm","<Gamepad>/buttonWest");Frame(new GamepadState());Frame(new GamepadState().WithButton(GamepadButton.West));
                Require(ControllerBindings.Pressed(profile,"menuConfirm",pad),"Remapped menu activation reads the actual button edge");
                Require(ControllerBindings.Conflicts(profile,"recover",ControllerBindings.Path(profile,"repair")).Any(action=>action.Id=="repair"),"Simultaneous driving conflicts are detected");
                InputSystem.RegisterLayout("{\"name\":\"Beta35SpecialPad\",\"extend\":\"Gamepad\"}");
                Require(ControllerBindings.PathsOverlap("<Beta35SpecialPad>/buttonSouth", "<Gamepad>/buttonSouth"), "Disconnected derived-layout button conflicts with its generic default");
                Require(!ControllerBindings.PathsOverlap("<Beta35SpecialPad>/buttonSouth", "<Gamepad>/buttonNorth"), "Different buttons remain independent");
                Require(ControllerBindings.PathsOverlap(pad.buttonSouth.path, "<Gamepad>/buttonSouth"), "Actual device path conflicts with generic layout path");
                InputSystem.RemoveLayout("Beta35SpecialPad");
                Require(!ControllerBindings.Conflicts(profile,"menuBack",ControllerBindings.Path(profile,"horn")).Any(action=>action.Id=="horn"),"Menu and driving contexts stay independent");
                ControllerBindings.Set(profile,"throttle","<Gamepad>/leftTrigger");Frame(new GamepadState{leftTrigger=.7f});
                Require(Mathf.Abs(input.Throttle-.7f)<.01f,"Remapped accelerator axis reaches ordinary pedal input");
                var joystickProfile = new PlayerProfile();
                joystick = InputSystem.AddDevice<Joystick>("Beta35Joystick");
                ControllerBindings.Set(joystickProfile,"throttle","<Joystick>/stick/x");
                ControllerBindings.Set(joystickProfile,"handbrake","<Joystick>/trigger");
                input.Profile = joystickProfile;
                input.VerificationPad = null;
                using (StateEvent.From(joystick,out var joystickEvent))
                {
                    // Trigger is a bitfield, which cannot receive a delta event.
                    joystick.stick.WriteValueIntoEvent(new Vector2(.75f,0),joystickEvent);
                    joystick.trigger.WriteValueIntoEvent(1f,joystickEvent);
                    InputSystem.QueueEvent(joystickEvent);
                }
                Frame(new GamepadState());
                bool joystickApplied = input.Throttle>.4f && input.Handbrake>.9f;
                result["joystickRemap"] = new JObject { ["throttle"] = input.Throttle, ["handbrake"] = input.Handbrake };
                input.Profile = profile;
                input.VerificationPad = pad;
                profile.transmissionMode = 1;
                ControllerBindings.Set(profile,"shiftUp",pad.rightShoulder.path);
                Frame(new GamepadState());Frame(new GamepadState().WithButton(GamepadButton.RightShoulder));
                bool aliasedShiftOnly = input.SelectedGear==1 && !input.CameraPressed;
                result["aliasedShift"] = new JObject { ["gear"] = input.SelectedGear, ["cameraPressed"] = input.CameraPressed };
                Require(joystickApplied && aliasedShiftOnly,"Joystick mappings apply without a gamepad, and aliased shift controls do not also cycle the camera");
                ControllerBindings.Set(profile,"shiftUp","<Gamepad>/rightShoulder");
                profile.transmissionMode = 0;
                bool captureCancelled=false;
                input.CaptureControl("horn",candidate=>captureCancelled=candidate==null);
                Frame(new GamepadState(),Key.Escape);
                Require(captureCancelled&&!input.Calibrating&&!input.PausePressed,
                    "Escape cancels capture without also issuing pause/menu navigation");
                var navigation = new ControllerMenuNavigation { Profile = profile };
                var controls = (System.Collections.Generic.List<ControllerMenuNavigation.Control>)typeof(ControllerMenuNavigation)
                    .GetField("controls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(navigation);
                for (int index = 0; index < 3; index++)
                    controls.Add(new ControllerMenuNavigation.Control { Id = index, Label = "Direction fixture " + index,
                        Screen = new Rect(index * 100, 0, 50, 40), Kind = ControllerMenuNavigation.ControlKind.Button });
                Frame(new GamepadState());
                bool neutralPress = keyboard.rightArrowKey.wasPressedThisFrame;
                Frame(new GamepadState(), Key.RightArrow);
                bool firstDirectionPress = keyboard.rightArrowKey.wasPressedThisFrame;
                navigation.Update(true, null);
                Require(navigation.Focused.Id == 1, "First keyboard direction reaches the next control");
                // A quick release/repress can share an InputSystem update. Its
                // new press edge must still move without waiting for key repeat.
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow));
                InputSystem.Update();
                bool freshDirection = keyboard.rightArrowKey.wasPressedThisFrame;
                navigation.Update(true, null);
                result["rapidDirection"] = new JObject { ["neutralPress"] = neutralPress,
                    ["firstPress"] = firstDirectionPress, ["freshPress"] = freshDirection,
                    ["focusedControl"] = navigation.Focused.Id, ["expectedControl"] = 2 };
                Require(freshDirection && navigation.Focused.Id == 2, "A fresh repeated direction responds immediately before the repeat timer");
                Frame(new GamepadState());
                PlayerProfile.StorageOverride=Path.Combine(Output,"synthetic-profile.json");Require(profile.Save(),"Synthetic preference save succeeds");
                var loaded=PlayerProfile.Load();Require(!loaded.LoadBlocked,"Saved profile reloads");
                Require(loaded.credits==4321&&loaded.careerName==profile.careerName&&loaded.garage.Active.id==car&&loaded.garage.Active.engine==2&&loaded.rewardedEvents.Contains("beta35-retained-event"),"Career, ownership, purchased hardware and rewards survive preference changes");
                Require(loaded.developerMenuEnabled&&ControllerBindings.Path(loaded,"menuConfirm")=="<Gamepad>/buttonWest","Developer and menu preferences persist");
                Require(ControllerBindings.Path(loaded,"horn")=="","Explicitly unbound action persists");
                var legacy=JObject.Parse(File.ReadAllText(PlayerProfile.StorageOverride));legacy.Remove("controllerBindings");legacy.Remove("developerMenuEnabled");
                File.WriteAllText(PlayerProfile.StorageOverride,legacy.ToString());loaded=PlayerProfile.Load();
                Require(!loaded.developerMenuEnabled&&ControllerBindings.Path(loaded,"horn")=="<Gamepad>/buttonEast","Existing saves default to previous controls and developer tools off");
                Require(loaded.credits==4321&&loaded.garage.Active.id==car,"Legacy additive migration preserves the career");
                result["status"]="passed";code=0;
            }
            catch(Exception error){result["status"]="failed";result["error"]=error.ToString();Debug.LogException(error);}
            finally
            {
                PlayerProfile.StorageOverride=originalPath;ControllerBindings.CurrentProfile=priorProfile;
                if(root)UnityEngine.Object.DestroyImmediate(root);
                if(pad!=null&&pad.added)InputSystem.RemoveDevice(pad);
                if(keyboard!=null&&keyboard.added)InputSystem.RemoveDevice(keyboard);
                if(joystick!=null&&joystick.added)InputSystem.RemoveDevice(joystick);
                if(priorPad!=null&&priorPad.added)priorPad.MakeCurrent();if(priorKeyboard!=null&&priorKeyboard.added)priorKeyboard.MakeCurrent();
                if(playerUpdates!=null)playerUpdates.SetValue(manager,priorUpdates);
                result["checks"]=checks;result["ownerProfileReadOrWritten"]=false;result["physicalHardwareTested"]=false;
                File.WriteAllText(Path.Combine(Output,"input-and-navigation.json"),result.ToString());
            }
            EditorApplication.Exit(code);
        }
    }
}
