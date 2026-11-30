using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEditor;using UnityEngine;
namespace EarthUnscripted.Editor { public static class CoordinatorCandidateContracts {
 public static void Run(){var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");if(at<0||File.Exists(args[at+1]))throw new InvalidOperationException("Fresh candidate report required");var r=new JObject();int code=1;try{
 r["developerLoanAndSave"]=GRDeveloperTrackContracts.RunContracts();
 r["audioAndHaptic"]=GTAudioHapticContracts.RunContracts();
 r["supportSafety"]=HADeveloperSupportDropContracts.RunContracts();
 r["roadParametersAndSources"]=HDDeveloperRoadContracts.RunContracts();
 r["autodriveInputAndTransmission"]=HKAutodriveContracts.RunContracts();
 r["budgetedTrafficJunctionPlanning"]=JC9TrafficPlanningContracts.RunContracts();
 JunctionPavingQueryVerification.Run();r["pavingQueryLegacyEquivalence"]="passed actual frozen original versus memo query";
 r["retainedRealPavingQuery"]=RetainedPavingQueryVerification.Run();
 VehiclePavingProjectionMemoVerification.Run();r["vehiclePavingProjectionMemo"]="passed actual frozen pre-change projection oracle";
 NativeProfileHeightIndexVerification.Run();r["nativeHeightQueryIndex"]="passed frozen original height oracle";
 PhysicalPersistenceVerification.Run();
 string migration=Path.Combine(Path.GetTempPath(),"EarthCandidateMigration-"+Guid.NewGuid().ToString("N"));if(ProfileMigrationSafetyVerification.Verify(migration)!=0)throw new InvalidOperationException("Profile migration safety failed "+migration);r["migrationEvidence"]=migration;
 r["pinnedUpgradedRoadProfile"]=PinnedRoadProfileVerification.RunContracts();
 r["resolvedCoveragePedals"]=CoveragePedalDirectionVerification.RunContracts();
 r["roadDriverStability"]=RoadDriverStabilityVerification.RunContracts();
 r["status"]="passed";code=0;
 }catch(Exception e){r["status"]="failed";r["error"]=e.ToString();Debug.LogException(e);}r["scope"]="Actual candidate compile, developer temporary loans/profile preservation, virtual input/audio/haptic hardware command serialization, loaded-contact support classifications, physical persistence/migration. Native gameplay pending; not full regression.";File.WriteAllText(args[at+1],r.ToString());EditorApplication.Exit(code);}
}}
