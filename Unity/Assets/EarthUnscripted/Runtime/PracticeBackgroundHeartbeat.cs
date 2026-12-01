using System;using UnityEngine;using UnityEngine.InputSystem;
namespace EarthUnscripted {public sealed class PracticeBackgroundHeartbeat:MonoBehaviour {
 public Action Pulse,ManualReset;float next;
 void Update(){if(Keyboard.current?.rKey.wasPressedThisFrame==true)ManualReset?.Invoke();if(Time.unscaledTime<next)return;next=Time.unscaledTime+2;Pulse?.Invoke();}
}}
