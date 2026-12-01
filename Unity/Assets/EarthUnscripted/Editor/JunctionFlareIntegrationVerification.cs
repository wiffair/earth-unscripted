using System;using UnityEngine;using UnityEditor;
namespace EarthUnscripted.Editor {
public static class JunctionFlareIntegrationVerification {
public static void Batch(){try{Run();Debug.Log("FOCUSED JUNCTION/TERRAIN OBSERVER INTEGRATION PASS");EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
public static void Run(){JunctionFlareVerification.Run();JunctionFlareConsumerVerification.Run();JunctionPavingBroadphaseVerification.Run();JunctionProducedObstaclesVerification.Run();JunctionStructuralConstraintsVerification.Run();TerrainSideEvidenceVerification.Run();VehicleProjectionCostVerification.Run();}
}}
