using System;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor {
// Root-owned serial integration gate: full normal regressions, contact invariants,
// existing actual-API driving fixtures, then one isolated Standard player.
public static class VehicleContactQaBuild {
 public static void VerifyFocused(){
  RecoveryPlacementVerification.Run();ImportedCarVisualVerification.VerifySteeringAlignment();
  BetaSteeringInputPathVerification.Run();BetaSingleSeatSteeringProofVerification.Run();
  PackControllerVerification.Run();VehiclePackExtensionVerification.Run();
  RoadCoverageLevelVerification.Run();TerrainPavementClearanceVerification.Run();
  VerticalTerrainPavementClearanceVerification.Run();TerrainSeamPavementClearanceVerification.Run();
  BristolTerrainContactVerification.Run();VehicleVergeVerification.Run();
  TyreAudioVerification.Run();TyreContactFrameVerification.Run();RoadTyreSurfaceVerification.Run();Beta42PolicyVerification.Run();
  Debug.Log("VEHICLE CONTACT FOCUSED REGRESSIONS PASS — full Beta10 suite remains incomplete");
 }
 public static void RunFocused(){try{VerifyFocused();SilverstoneQaRebuild.Run();}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
 public static void Run(){try{Beta10Verification.Run();TyreContactFrameVerification.Run();SilverstoneQaRebuild.Run();}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
}}
