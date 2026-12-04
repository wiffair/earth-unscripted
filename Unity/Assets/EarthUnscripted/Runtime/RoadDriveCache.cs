using System;using System.IO;using System.Diagnostics;using UnityEngine;
namespace EarthUnscripted {
 public static class RoadDriveCache {
  /// <summary>Restore an exact previously owned cache selection after a developer loan.</summary>
  internal static void RestoreOverride(string previousRoot){OverrideRoot=previousRoot;}
  public static string OverrideRoot{get;private set;}public static bool UsingCache=>OverrideRoot==null;
  static string Quote(string s)=>"\""+s.Replace("\"","\\\"")+"\"";
  public static void Configure(bool useCache,string preparedRoot=null){if(useCache){OverrideRoot=null;return;}if(OverrideRoot!=null)return;string source=SinglePlayerBeta.BaseWorldCacheRoot;string root=preparedRoot??Path.Combine(Application.temporaryCachePath,"EarthUnscriptedBetaWorld-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
   try {foreach(string name in new[]{"Raw","OpenStreetMap","FarTerrain"}){string from=Path.Combine(source,name),to=Path.Combine(root,name);Directory.CreateDirectory(from);var start=new ProcessStartInfo{UseShellExecute=false,CreateNoWindow=true};if(Application.platform==RuntimePlatform.WindowsPlayer){start.FileName="cmd.exe";start.Arguments="/c mklink /J "+Quote(to)+" "+Quote(from);}else{start.FileName="/bin/ln";start.Arguments="-s "+Quote(from)+" "+Quote(to);}using(var p=Process.Start(start)){if(!p.WaitForExit(5000)){p.Kill();throw new IOException("Source-cache link timed out");}if(p.ExitCode!=0)throw new IOException("Source-cache link failed");}}
   string settings=Path.Combine(source,"storage-settings.json");if(File.Exists(settings))File.Copy(settings,Path.Combine(root,"storage-settings.json"));OverrideRoot=root;
   }catch{OverrideRoot=null;throw;}
  }
 }
}