using System;using System.Globalization;using UnityEngine;
namespace EarthUnscripted {
 public sealed class AiRoadOptionsUI {
  string motorway,other,error;bool loaded;string lastOwner;
  public bool Valid=>error==null;
  public void Draw(DeveloperRoadRequest r,GameSession owner){
   if(!loaded||lastOwner!=PlayerProfile.StoragePath){loaded=true;lastOwner=PlayerProfile.StoragePath;if(!string.IsNullOrEmpty(owner.Profile.aiRoadOptionsJson))try{var saved=DeveloperRoadRequest.ReadSavedOptions(owner.Profile.aiRoadOptionsJson);r.DriverIndex=saved.DriverIndex;r.motorwayMaxMph=saved.motorwayMaxMph;r.otherMaxMph=saved.otherMaxMph;r.learning=saved.learning;r.obeyTrafficLights=saved.obeyTrafficLights;r.obeyPrioritySigns=saved.obeyPrioritySigns;r.obeySpeedLimits=saved.obeySpeedLimits;r.obeyRoadMarkings=saved.obeyRoadMarkings;r.useWorldCache=saved.useWorldCache;r.autoResetAndRepair=saved.autoResetAndRepair;}catch(Exception){}motorway=r.motorwayMaxMph.ToString(CultureInfo.InvariantCulture);other=r.otherMaxMph.ToString(CultureInfo.InvariantCulture);}
   string before=JsonUtility.ToJson(r);r.instructor=ControllerLayoutGUI.Toolbar(r.instructor?1:0,new[]{"LEARNING DRIVER","FIXED INSTRUCTOR"})==1;bool driverControlsEnabled=GUI.enabled;GUI.enabled=driverControlsEnabled&&!r.instructor;r.driverName=NamedDriverPicker.Draw(r.driverName);GUI.enabled=driverControlsEnabled;GUILayout.BeginHorizontal();GUILayout.Label("Maximum mph (0 = unlimited)",GUILayout.Width(220));GUILayout.Label("Motorway",GUILayout.Width(75));motorway=ControllerLayoutGUI.TextField(motorway,24,GUILayout.Width(85));GUILayout.Label("Other roads",GUILayout.Width(90));other=ControllerLayoutGUI.TextField(other,24,GUILayout.Width(85));GUILayout.EndHorizontal();
   bool a=DeveloperRoadRequest.TryMaximum(motorway,out float m),b=DeveloperRoadRequest.TryMaximum(other,out float o);error=a&&b?null:"Enter a positive mph value or 0 for unlimited.";if(a)r.motorwayMaxMph=m;if(b)r.otherMaxMph=o;if(error!=null)GUILayout.Label(error);
   GUILayout.BeginHorizontal();r.obeyTrafficLights=ControllerLayoutGUI.Toggle(r.obeyTrafficLights,"Traffic lights");r.obeyPrioritySigns=ControllerLayoutGUI.Toggle(r.obeyPrioritySigns,"Stop / give way");r.obeySpeedLimits=ControllerLayoutGUI.Toggle(r.obeySpeedLimits,"Speed limits");r.obeyRoadMarkings=ControllerLayoutGUI.Toggle(r.obeyRoadMarkings,"Road markings");GUILayout.EndHorizontal();
   GUILayout.BeginHorizontal();r.learning=ControllerLayoutGUI.Toggle(r.learning,"Learning");r.useWorldCache=ControllerLayoutGUI.Toggle(r.useWorldCache,"Use generated world cache");GUILayout.EndHorizontal();GUILayout.Label(r.useWorldCache?"Reuse prepared roads and scenery.":"Rebuild roads and scenery; keep downloaded maps.",new GUIStyle(GUI.skin.label){fontSize=12});
   r.autoResetAndRepair=ControllerLayoutGUI.Toggle(r.autoResetAndRepair,"Auto reset and repair after crashes");
   if(before!=JsonUtility.ToJson(r)&&Valid){owner.Profile.aiRoadOptionsJson=JsonUtility.ToJson(r);owner.Profile.Save();}
  }
 }
}