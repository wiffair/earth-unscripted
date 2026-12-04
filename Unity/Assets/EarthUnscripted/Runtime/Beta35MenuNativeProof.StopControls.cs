using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthUnscripted
{
    public sealed partial class Beta35MenuNativeProof
    {
        /// <summary>
        /// Cancellation and persistence-refusal fixtures use the ordinary car,
        /// actual menu callbacks and private save destinations. Focus callback
        /// injection tests callback handling; it is not an OS focus-change claim.
        /// </summary>
        IEnumerator VerifyTransmissionCancellation()
        {
            string storage = PlayerProfile.StorageOverride;
            bool inputEnabled = owner.Input.enabled;
            try
            {
                Require(owner.Profile.transmissionMode==0,"Cancellation fixture begins in Automatic");
                owner.ResumeDrive();
                float began=Time.realtimeSinceStartup;
                while (owner.Menu || !owner.DrivePresentationReady)
                {
                    Require(Time.realtimeSinceStartup-began<30,"Cancellation fixture reaches ordinary driving");
                    yield return null;
                }
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.W));
                yield return new WaitForSecondsRealtime(2);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                yield return null;
                Require(owner.Car.AbsoluteSpeed>.5f,"Cancellation begins with an actually moving car");
                owner.SetMenu(true);

                yield return RequestTransmissionChoice(1);
                Require(CurrentMenuStop().Pending,"Moving request is pending before explicit Cancel");
                yield return ActivateRenderedButton("CANCEL TRANSMISSION CHANGE");
                AssertTransmissionRetained("Explicit Cancel");
                yield return Capture("transmission-cancelled");

                Require(owner.Car.AbsoluteSpeed>.5f,"The cancelled car remains physically moving in the paused menu");
                yield return RequestTransmissionChoice(1);
                Require(CurrentMenuStop().Pending,"Second choice creates a fresh pending stop");
                CurrentMenuStop().SendMessage("OnApplicationFocus",false);
                AssertTransmissionRetained("Injected focus-loss callback");

                yield return RequestTransmissionChoice(1);
                Require(CurrentMenuStop().Pending,"Back cancellation begins while the stop is pending");
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Backspace));
                yield return null;
                yield return new WaitForEndOfFrame();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                yield return null;
                AssertTransmissionRetained("Actual Backspace input");
                Require(menu.MenuTab==37,"Back returns to Controllers after cancelling the stop");

                owner.Input.enabled=false;
                yield return RequestTransmissionChoice(1);
                AssertTransmissionRetained("Disabled input admission refusal");
                Require(CurrentMenuStop().ChoiceRetained,"Refusal is reported as the previous choice retained");
                yield return Capture("transmission-refused");
                owner.Input.enabled=inputEnabled;

                // Deliberate external physics-stall fixture: preserve the real
                // moving rigidbody, but pause simulation after the request. The
                // production real-time deadline must release brake ownership
                // and retain the choice even when physics cannot make progress.
                // This is timeout handling, not a claim of braking performance.
                yield return RequestTransmissionChoice(1);
                Require(CurrentMenuStop().Pending, "Timeout fixture starts a real moving request");
                Time.timeScale = 0;
                began = Time.realtimeSinceStartup;
                while (CurrentMenuStop().Pending)
                {
                    Require(Time.realtimeSinceStartup - began < 33, "Real-time stop deadline remains bounded during a physics stall");
                    yield return null;
                }
                AssertTransmissionRetained("Thirty-second timeout with injected physics stall");
                Require(CurrentMenuStop().Status.Contains("in time"), "Timeout explains why the choice was retained");
                Require(Time.realtimeSinceStartup - began >= 29, "Timeout fixture exercises the production thirty-second deadline");
                report["timeoutPhysicsStallInjected"] = true;
                yield return Capture("transmission-timeout");

                string refusedDestination=Path.Combine(output,"transmission-save-refusal","profile.json");
                Directory.CreateDirectory(refusedDestination);
                PlayerProfile.StorageOverride=refusedDestination;
                yield return RequestTransmissionChoice(1);
                began=Time.realtimeSinceStartup;
                while (CurrentMenuStop().Pending)
                {
                    Require(owner.Profile.transmissionMode==0,"Write-refusal fixture retains old mode while braking");
                    Require(Time.realtimeSinceStartup-began<33,"Write-refusal fixture completes the real physical stop");
                    yield return null;
                }
                Require(owner.Profile.transmissionMode==0 && owner.Car.AbsoluteSpeed<.1f && owner.Menu && Time.timeScale==0,
                    "Failed mode save retains Automatic after a real stop and leaves the menu paused");
                string message=(string)typeof(DrivingUI).GetField("bindingMessage",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);
                Require(message.Contains("Could not save"),"Mode save refusal is visible to the player");
                yield return Capture("transmission-save-failed");
                PlayerProfile.StorageOverride=storage;
                Require(owner.Profile.Save(),"Normal private saving resumes after the fault fixture");
                Require(PlayerProfile.Load().transmissionMode==0,"Old mode remains persisted after failure recovery");
                report["transmissionCancellationPassed"]=true;
                report["focusCallbackInjected"]=true;
            }
            finally
            {
                var operation=CurrentMenuStop();
                if (operation && operation.Pending) operation.Cancel();
                PlayerProfile.StorageOverride=storage;
                owner.Input.enabled=inputEnabled;
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
            }
        }

        MenuControlledStop CurrentMenuStop() => (MenuControlledStop)typeof(DrivingUI)
            .GetField("menuStop",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu);

        IEnumerator RequestTransmissionChoice(int target)
        {
            Page(34);
            yield return new WaitForEndOfFrame();
            var choice=menu.ControllerMenus.Controls.First(item=>item.Label.StartsWith("Choose AUTOMATIC /",StringComparison.Ordinal));
            Set(menu.ControllerMenus,"focused",choice.Id);
            Set(menu.ControllerMenus,"adjust",target-owner.Profile.transmissionMode);
            yield return new WaitForEndOfFrame();
        }

        void AssertTransmissionRetained(string action)
        {
            Require(!CurrentMenuStop().Pending && owner.Profile.transmissionMode==0 && owner.Menu &&
                Time.timeScale==0 && !owner.Input.ControlledStop,action+" retains Automatic and restores a paused menu");
        }
    }
}
