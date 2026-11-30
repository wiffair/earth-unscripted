using System;using System.IO;using UnityEngine;using Newtonsoft.Json.Linq;using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
 public static class HudLeftCursorContracts
 {
  static int checks;static void Need(bool yes,string why){checks++;if(!yes)throw new Exception(why);}
  public static void Run()
  {
   foreach(var screen in new[]{new Vector2Int(1440,900),new Vector2Int(1920,1080),new Vector2Int(3456,2168),new Vector2Int(1280,800)})
   foreach(var matrix in new[]{Matrix4x4.identity,Matrix4x4.Scale(new Vector3(2.4f,2.4f,1)),Matrix4x4.TRS(new Vector3(96,25,0),Quaternion.identity,new Vector3(1.35f,1.35f,1))})
   {
    float scale=Mathf.Min(screen.x/1440f,screen.y/900f);var r=TrackTimingHud.HistoryBounds(screen.x,screen.y,matrix,false);var actual=matrix.MultiplyPoint3x4(new Vector3(r.x,r.y,0));float expectedX=(screen.x-1440*scale)*.5f+28*scale,expectedY=(screen.y-900*scale)*.5f+136*scale;Need(Mathf.Abs(actual.x-expectedX)<.001f&&Mathf.Abs(actual.y-expectedY)<.001f,"Lap history is not directly below left circuit card across GUI canvases");var detailed=TrackTimingHud.HistoryBounds(screen.x,screen.y,matrix,true);Need(detailed.y>r.y,"Detailed HUD overlaps lap history");
   }
   var cursor=new DrivingCursorVisibility();Need(cursor.Step(0,true,true,false),"Cursor missing on entering drive");Need(cursor.Step(2.99,true,true,false),"Cursor hides too early");Need(!cursor.Step(3,true,true,false),"Idle driving cursor never hides");Need(cursor.Step(4,true,true,true),"Mouse activity failed to restore cursor");Need(!cursor.Step(7,true,true,false),"Restored cursor never hides again");Need(cursor.Step(8,true,false,false)&&cursor.Step(50,true,false,false),"Menu cursor hidden");Need(cursor.Step(51,true,true,false)&&!cursor.Step(54,true,true,false),"Drive resume did not get3second grace");Need(cursor.Step(55,false,true,false),"Unfocused app hid OS pointer");Need(cursor.Step(56,true,true,false)&&!cursor.Step(59,true,true,false),"Focus return did not reset idle grace");bool invalid=false;try{cursor.Step(58,true,true,false);}catch(ArgumentException){invalid=true;}Need(invalid,"Cursor accepted backwards time");
   File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-hud-left-cursor-checks.json",new JObject{["passed"]=true,["checks"]=checks,["historyAnchoredBelowLeftCircuitCard"]=true,["multipleResolutionsAndGuiCanvases"]=true,["cursorIdleSeconds"]=DrivingCursorVisibility.IdleSeconds,["mouseMenuAndFocusRestore"]=true}.ToString());
  }
 }
}
