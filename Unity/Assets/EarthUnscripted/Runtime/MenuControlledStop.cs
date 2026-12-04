using System;
using System.Collections;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// A menu-owned service-brake manoeuvre. The menu stays open while ordinary
    /// physics brings the car to rest; no velocity, pose, collider or support guard
    /// is overridden. The callback runs only below 0.1 metres/second. Cancellation,
    /// focus loss and timeout retain the old setting and restore the paused state.
    /// </summary>
    public sealed class MenuControlledStop : MonoBehaviour
    {
        const float StoppedSpeedMetresPerSecond = .1f;
        const float TimeoutSeconds = 30;
        GameSession owner;
        Coroutine operation;
        public bool Pending => operation != null;
        public bool ChoiceRetained { get; private set; }
        public string Status { get; private set; } = "";

        public bool Begin(GameSession session, Action whenStopped)
        {
            if (Pending) Cancel();
            if (!session || !session.BootReady || !session.Menu || !session.Car || session.Network.Active || !session.Input.enabled)
            { ChoiceRetained=true;Status = "Pause a local, manually controlled car before applying this change."; return false; }
            owner = session;ChoiceRetained=false;
            if (owner.Car.AbsoluteSpeed < StoppedSpeedMetresPerSecond)
            { whenStopped(); return true; }
            Status = "Stopping the car before applying your change…";
            owner.Input.ControlledStop = true;
            Time.timeScale = 1;
            operation = StartCoroutine(Stop(whenStopped));
            return true;
        }

        IEnumerator Stop(Action whenStopped)
        {
            float began = Time.realtimeSinceStartup;
            while (owner && owner.Menu && owner.Input.enabled && owner.Car.AbsoluteSpeed >= StoppedSpeedMetresPerSecond)
            {
                if (Time.realtimeSinceStartup - began >= TimeoutSeconds)
                { Finish("Could not stop safely in time. Your previous setting is retained.",true); yield break; }
                yield return null;
            }
            bool stopped = owner && owner.Menu && owner.Car.AbsoluteSpeed < StoppedSpeedMetresPerSecond;
            Finish(stopped ? "Car stopped. Applying your choice." : "Change cancelled; previous setting retained.",!stopped);
            if (stopped) whenStopped();
        }

        void Finish(string status,bool retained=false)
        {
            if (owner) { owner.Input.ControlledStop = false; if (owner.Menu) Time.timeScale = 0; }
            operation = null; Status = status;ChoiceRetained=retained;
        }

        public void Cancel()
        {
            if (operation != null) StopCoroutine(operation);
            Finish("Change cancelled; previous setting retained.",true);
        }
        void OnApplicationFocus(bool focused) { if (!focused && Pending) Cancel(); }
        void OnDisable() { if (Pending) Cancel(); }
    }
}
