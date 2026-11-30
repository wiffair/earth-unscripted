using System;
using System.IO;
using EarthUnscripted.NewbridgePrototype;
using UnityEngine;

namespace EarthUnscripted
{
    internal sealed class PavingResourceLaunch
    {
        internal readonly string SettingsPath,SettingsSha256;
        internal readonly long MemoBytes;
        internal readonly bool ExplicitSettings,DenseDiagnostics,DenseRouteDiagnostic,PrivateAdmitted;
        internal PavingResourceLaunch(string path,string sha,long memo,bool dense,bool route,bool admitted)
        {SettingsPath=path;SettingsSha256=sha;MemoBytes=memo;ExplicitSettings=path!=null;DenseDiagnostics=dense;DenseRouteDiagnostic=route;PrivateAdmitted=admitted;}
    }
    // Private startup only. No monitor/controller, sampling, or profile persistence.
    internal static class FixedPavingResourceStartup
    {
        const string ResourceFlag="-earthUnscriptedResourceSettings",DiagnosticFlag="-earthUnscriptedDenseDiagnostics",RouteFlag="-earthUnscriptedDenseRouteDiagnostic";
        static readonly object Gate=new object();
        static bool configured,capturedDiagnostics,capturedRoute;
        static PavingResourceLaunch capturedLaunch;
        static string capturedPath;static Exception configurationFailure;
        static bool Requested(string[] args)=>Array.IndexOf(args,ResourceFlag)>=0||Array.IndexOf(args,DiagnosticFlag)>=0||Array.IndexOf(args,RouteFlag)>=0;

        internal static PavingResourceLaunch Captured
        {
            get{lock(Gate){if(!configured||configurationFailure!=null||capturedLaunch==null)throw new InvalidOperationException("Resource startup has no successfully captured decision");return capturedLaunch;}}
        }

        // Called first in SinglePlayerBeta.Initialize, BEFORE any ProductRoot,
        // DataRoot/profile/cache selection. Uses the existing strict private-root
        // marker/GUID/no-link validator; never resolves the ordinary owner path.
        internal static void ValidateBeforeBetaStorage(string[] args)
        {
            if(!Requested(args))return;
            if(!SinglePlayerBeta.Enabled||Application.companyName!="Earth Unscripted"||Application.productName!=ProductIdentity.BetaName||
                !PrivateBetaProductRoot.Requested(args)||!File.Exists(Path.Combine(Application.streamingAssetsPath,"CoordinatorPrivateBuild.json")))
                throw new InvalidOperationException("Resource/dense trials require the marked coordinator private beta and explicit isolated storage");
            PrivateBetaProductRoot.Initialize(args,Path.GetTempPath(),true);
            if(!PrivateBetaProductRoot.Active)throw new InvalidOperationException("Validated private product root required before experimental startup");
        }
        internal static void Configure(string[] args)
        {
            string path=null;bool diagnostics=false,route=Array.IndexOf(args,RouteFlag)>=0;
            for(int i=0;i<args.Length;i++)
            {
                if(args[i]==ResourceFlag)
                {
                    if(path!=null||i+1>=args.Length||string.IsNullOrWhiteSpace(args[i+1])||!Path.IsPathRooted(args[i+1]))
                        throw new ArgumentException("One absolute resource settings path required");
                    path=Path.GetFullPath(args[++i]);
                }
                else if(args[i]==DiagnosticFlag)
                {
                    if(diagnostics)throw new ArgumentException("Duplicate dense diagnostic flag");
                    diagnostics=true;
                }
            }
            if(path!=null||diagnostics||route)
            {
                // The early validated bootstrap owns the lease/output/profile;
                // this assertion occurs before opening settings or loading profile.
                if(!SinglePlayerBeta.Enabled||!PrivateBetaProductRoot.Requested(args)||!PrivateBetaProductRoot.Active||!SinglePlayerBeta.OwnsSession||
                    string.IsNullOrEmpty(SinglePlayerBeta.VerificationOutput)||string.IsNullOrEmpty(SinglePlayerBeta.DataRoot)||
                    PlayerProfile.StorageOverride!=Path.Combine(SinglePlayerBeta.DataRoot,"beta-save.json"))
                    throw new InvalidOperationException("Owned private beta output and disposable profile must be admitted before resource settings");
            }
            lock(Gate)
            {
                if(configured)
                {
                    if(configurationFailure!=null)throw new InvalidOperationException("Resource startup previously failed; retry/read refused",configurationFailure);
                    if(path!=capturedPath||diagnostics!=capturedDiagnostics||route!=capturedRoute)throw new InvalidOperationException("Process resource startup is already captured; changed requests refused");
                    return; // Second Awake reuses exact first byte snapshot decision.
                }
                configured=true;capturedPath=path;capturedDiagnostics=diagnostics;capturedRoute=route;
                try
                {
                    var settings=path==null?null:PavingResourceSettings.ReadExplicit(path);
                    if(settings!=null&&(settings.Automatic||
                        (settings.FixedMemoMiB!=128&&settings.FixedMemoMiB!=256&&settings.FixedMemoMiB!=512)||
                        settings.MaximumMemoMiB!=settings.FixedMemoMiB||settings.TotalMemoMiB!=settings.FixedMemoMiB))
                        throw new InvalidDataException("Only fixed128/256/512 with equal per-memo and total limits are admitted; auto is not implemented");
                    var launch=new PavingResourceLaunch(path,settings?.Identity,(settings?.FixedMemoMiB??128)*PavingResourceSettings.MiB,diagnostics,route,path!=null||diagnostics||route);
                    if((settings!=null||diagnostics||route)&&PavingMemoBudgetBroker.HasActiveLease)throw new InvalidOperationException("Resource settings must precede memo ownership");
                    if(settings!=null)PavingMemoBudgetBroker.Publish(new PavingResourceDecision(
                        settings.FixedMemoMiB*PavingResourceSettings.MiB,settings.TotalMemoMiB*PavingResourceSettings.MiB,
                        false,false,1,settings.Identity,"explicit-fixed-startup-no-os-governor",1));
                    NewbridgeWorld.DenseDiagnosticsEnabled=diagnostics;capturedLaunch=launch;
                }
                catch(Exception error){configurationFailure=error;throw;}
            }
        }
    }
}
