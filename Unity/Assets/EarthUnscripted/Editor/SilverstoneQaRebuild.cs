using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
namespace EarthUnscripted.Editor {
// Private harness iteration only, after the complete Standard gates passed in BA.
// Retains the same project/player settings and copies the same canonical worker.
public static class SilverstoneQaRebuild {
 public static void Run(){try{
  QaProjectionSwitchVerification.Run();
  FredDriverRetirementVerification.Run();
  if(PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Standalone)!=SinglePlayerBeta.Identifier)throw new Exception("Standard identifier required");
  var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-earthUnscriptedSharedOutput");if(i<0)throw new Exception("Fresh output required");string output=Path.GetFullPath(args[i+1]);if(Directory.Exists(output))throw new Exception("Output exists");Directory.CreateDirectory(output);
  string app=Path.Combine(output,"Earth Unscripted Beta.app");var report=BuildPipeline.BuildPlayer(EditorBuildSettings.scenes,app,BuildTarget.StandaloneOSX,BuildOptions.None);if(report.summary.result!=BuildResult.Succeeded)throw new Exception("Player build failed");
  string worker=Path.GetFullPath("AutomaticWorldWorker"),dest=Path.Combine(app,"Contents/Resources/AutomaticWorld");foreach(string source in Directory.GetFiles(worker,"*",SearchOption.AllDirectories)){string target=Path.Combine(dest,source.Substring(worker.Length+1));Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(source,target,false);}
  Debug.Log("SILVERSTONE PRIVATE HARNESS REBUILD PASS");EditorApplication.Exit(0);
 }catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
}}
