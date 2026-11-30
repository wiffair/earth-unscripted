using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Clipper2Lib;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
using EarthUnscripted.ClipperHelper;
using Newtonsoft.Json.Linq;
using UnityEditor;
namespace EarthUnscripted.Editor
{
    // Coordinator-invoked focused reproduction. No build, launch, import hook,
    // runtime fallback, geometry omission or assertion weakening is installed.
    public static class PFJunctionPavingContourPrecisionVerification
    {
        const string SourceSha="d309f5bc9775a79894a487c0447db257da8d65505abddd2d815a737aef430f34";
        static readonly MethodInfo Group=typeof(NewbridgeWorld).GetMethod("GroupJunctionPavingContours",BindingFlags.Static|BindingFlags.NonPublic);
        static readonly MethodInfo Triangulate=typeof(NewbridgeWorld).GetMethod("PavingTriangles",BindingFlags.Static|BindingFlags.NonPublic);
        static int checks;
        static readonly JArray phases=new JArray();
        static void Check(bool value,string message){checks++;if(!value)throw new InvalidDataException("PF paving precision: "+message);}
        static bool Finite(double n)=>!double.IsNaN(n)&&!double.IsInfinity(n);
        static string Sha(byte[] data){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
        static Exception Cause(Exception e)=>e is TargetInvocationException&&e.InnerException!=null?Cause(e.InnerException):e;
        static bool ExpectedFailure(Action action)
        {
            try{action();return false;}
            catch(Exception e){var cause=Cause(e);if(cause is InvalidOperationException&&cause.Message=="Junction paving hole has no containing outer contour")return true;throw;}
        }
        static PathD Shift(PathD p,PointD shift)=>new PathD(p.Select(v=>new PointD(v.x+shift.x,v.y+shift.y)));
        static double StableArea(PathsD paths)
        {
            double result=0;
            foreach(var p in paths){var a=p[0];for(int i=1;i+1<p.Count;i++)result+=((p[i].x-a.x)*(p[i+1].y-a.y)-(p[i+1].x-a.x)*(p[i].y-a.y))*.5;}
            return result;
        }
        public static void Run()
        {
            bool expectOld=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_PF_EXPECT_OLD_FAILURE")=="1";
            Check(Group!=null&&Triangulate!=null,"actual runtime contour and triangulation methods exist");
            Debug.Log("PF PAVING exact native source starts; expectOld="+expectOld);
            string path=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_PF_SOURCE_MAP");
            Check(!string.IsNullOrEmpty(path),"exact failed native source-map path required");
            var bytes=File.ReadAllBytes(path);Check(Sha(bytes)==SourceSha,"exact native tile8,-2 source SHA");
            var map=JsonUtility.FromJson<NewbridgeWorld.Map>(System.Text.Encoding.UTF8.GetString(bytes));
            Check(map.tileX==8&&map.tileZ==-2,"actual failed numeric core identity");
            if(expectOld)
            {
                Check(ExpectedFailure(()=>NewbridgeWorld.PlanJunctionPaving(map)),"old full production planner reproduces actual source admission failure");
                phases.Add(new JObject{["phase"]="exact-native-source-old",["expectedFailureReproduced"]=true,["sourceSha256"]=SourceSha});
            }
            else
            {
            // This executes the full existing planner, including ownership,
            // obstacle, structural/grade and rejection validation. It does not
            // substitute a flat ribbon or declare ready source in the world.
            var patches=NewbridgeWorld.PlanJunctionPaving(map);
            Check(patches!=null&&patches.Count>0,"actual full source planner produces paving after normal strict validation");
            foreach(var patch in patches)
            {
                Check(patch.outline!=null&&patch.outline.Count>=3,"closed paving patch");
                Check(patch.outline.All(v=>Finite(v.x)&&Finite(v.y)),"finite actual paving vertices");
                Check(Math.Abs(Clipper.Area(patch.outline))>.0001,"existing production patch area filter");
                Check(patch.triangles!=null&&patch.triangles.Count>0,"actual triangulated patch");
                foreach(var triangle in patch.triangles)Check(triangle.Count==3&&triangle.All(v=>Finite(v.x)&&Finite(v.y)),"finite produced triangles");
            }
            phases.Add(new JObject{["phase"]="exact-native-source-after",["sourceSha256"]=SourceSha,["patches"]=patches.Count});
            }
            Debug.Log("PF PAVING exact native source complete; synthetic begins");
            // Valid near-boundary hole. Independent millimetre rounding moves
            // the tip to x+y=10.002 while the rounded outer has x+y=10.001.
            var outer=new PathD{new PointD(0,0),new PointD(10.00149,0),new PointD(0,10.00149)};
            var hole=new PathD{new PointD(2.0006,8.0006),new PointD(3,6),new PointD(1.5,6)};
            if(Clipper.Area(hole)>0)hole.Reverse();
            int synthetic=0;
            foreach(var shift in new[]{new PointD(0,0),new PointD(12288,-3072),new PointD(100000,200000),new PointD(-100000,-200000),new PointD(1000000,1000000),new PointD(-1000000,-1000000)})
            {
                var input=new PathsD{Shift(outer,shift),Shift(hole,shift)};
                var expected=Clipper.Union(input,new PathsD(),FillRule.NonZero,8);
                Check(expected.Count==2&&expected.Count(p=>Clipper.Area(p)<0)==1,"fine canonical union retains actual positive shell and negative hole");
                if(expectOld)
                {
                    Check(ExpectedFailure(()=>Group.Invoke(null,new object[]{input})),"old production grouping reproduces re-quantization failure");
                    synthetic++;continue;
                }
                var groups=(PathsD[])Group.Invoke(null,new object[]{input});Check(groups.Length==1&&groups[0].Count==2,"one actual parent owns its genuine hole");
                var triangles=new PathsD();foreach(var group in groups)triangles.AddRange((PathsD)Triangulate.Invoke(null,new object[]{group}));
                var actual=Clipper.Union(triangles,new PathsD(),FillRule.NonZero,8);
                double difference=Math.Abs(StableArea(Clipper.Difference(expected,actual,FillRule.NonZero,8)))+Math.Abs(StableArea(Clipper.Difference(actual,expected,FillRule.NonZero,8)));
                Check(difference<.000001,"unchanged full NonZero filled-set, not filled-in or discarded hole");
                Check(Math.Abs(StableArea(expected)-StableArea(triangles))<.000001,"stable local signed area matches canonical input");
                var insideHole=new PointD(2.1+shift.x,7+shift.y);
                Check(triangles.All(p=>Clipper.PointInPolygon(insideHole,p,8)==PointInPolygonResult.IsOutside),"hole remains physically unpaved");synthetic++;
            }
            phases.Add(new JObject{["phase"]="synthetic",["translations"]=synthetic,["expectedOldFailure"]=expectOld});
        }

        static string FileSha(string path)=>Sha(File.ReadAllBytes(path));
        static RuntimeConfig CurrentPackagedConfig(JObject report)
        {
            string bundle=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_PF_HELPER_BUNDLE");
            Check(!string.IsNullOrEmpty(bundle)&&Path.IsPathRooted(bundle),"explicit current packaged helper bundle required");
            string manifestPath=Path.Combine(bundle,"manifest.json");
            string expectedManifest=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_PF_HELPER_MANIFEST_SHA256");
            Check(expectedManifest!=null&&expectedManifest.Length==64&&FileSha(manifestPath)==expectedManifest,"root-pinned exact current packaged helper manifest");
            var manifest=JObject.Parse(File.ReadAllText(manifestPath));
            var files=(JObject)manifest["files"];Check(files!=null&&files.Count>0&&files.Count<=1024,"bounded actual helper file pins");
            foreach(var item in files.Properties())
            {
                Check(!Path.IsPathRooted(item.Name)&&!item.Name.Contains("\\")&&!item.Name.Split('/').Any(p=>p==".."||p=="."||p.Length==0),"safe packaged relative path");
                string path=Path.Combine(bundle,item.Name);Check((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0&&FileSha(path)==(string)item.Value,"actual packaged helper SHA "+item.Name);
            }
            string runtime=Path.Combine(bundle,"dotnet/dotnet"),host=Path.Combine(bundle,"host/ClipperHost.dll");
            Check((string)files["host/ClipperHost.dll"]==(string)manifest["hostSha256"]&&
                  (string)files["dotnet/dotnet"]==(string)manifest["runtimeSha256"],"packaged host/runtime declaration matches pinned actual files");
            string identityPath=Path.GetFullPath(Path.Combine(Application.dataPath,"../../SOURCE_IDENTITY.json"));
            var identity=JObject.Parse(File.ReadAllText(identityPath));
            report["helperBundle"]=bundle;report["helperManifestSha256"]=FileSha(manifestPath);report["actualHostSha256"]=FileSha(host);report["actualRuntimeSha256"]=FileSha(runtime);report["helperPackagedDeclaration"]=manifest.DeepClone();report["currentSourceIdentitySha256"]=FileSha(identityPath);report["runtimeContext"]=identity["sharedSource"];
            return new RuntimeConfig(runtime,host,(string)manifest["hostSha256"],(string)identity["sharedSource"]);
        }
        public static void Batch()=>BatchCore(false);
        public static void BatchHelper()=>BatchCore(true);
        static void BatchCore(bool helper)
        {
            checks=0;phases.Clear();string output=null;Exception failure=null;int code=1;
            var report=new JObject{["status"]="failed",["expectedOldFailure"]=Environment.GetEnvironmentVariable("EARTH_UNSCRIPTED_PF_EXPECT_OLD_FAILURE")=="1",["helperRequested"]=helper,["scope"]="Focused actual source8 full production paving planner and synthetic whole-filled-set preservation only. Old-mode success means the specific failure was reproduced. No native support/collider, performance, full-regression or overall-model pass."};
            bool suppressed=GameSession.SuppressAutomaticLaunch;var physicsMode=Physics.simulationMode;float delta=Time.fixedDeltaTime,scale=Time.timeScale;
            try
            {
                var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-earthCandidateReport");
                if(at<0||at+1>=args.Length)throw new InvalidDataException("Fresh explicit -earthCandidateReport required");
                output=Path.GetFullPath(args[at+1]);Check(output.StartsWith("/private/tmp/",StringComparison.Ordinal)&&!File.Exists(output),"fresh private report path");
                Check(!Application.isPlaying&&UnityEngine.Object.FindAnyObjectByType<GameSession>()==null&&ClipperHelperAdmission.Config==null,"fresh no-owner-session/no-proof Editor fixture");
                if(helper)
                {
                    var baseline=ClipperHelperAdmission.CaptureReport();report["helperBefore"]=baseline;
                    Check((long)baseline["actualQueries"]==0&&(long)baseline["scopes"]==0&&!(bool)baseline["activeOwnerOutstanding"],"fresh process has no prior helper queries, scopes or owner");
                    var config=CurrentPackagedConfig(report);
                    using(ClipperHelperAdmission.BeginEditorProof(config))
                    {
                        Run();var observed=ClipperHelperAdmission.CaptureReport();report["helperObserved"]=observed;
                        Check((long)observed["actualQueries"]>0,"actual admitted helper queries executed");
                        Check((long)observed["fallbacks"]==0&&(long)observed["failures"]==0&&(long)observed["declines"]==0&&(long)observed["canceledScopes"]==0&&(long)observed["executeFalseCount"]==0,"actual helper proof without fallback/failure/decline/cancel");
                        Check((bool)observed["cleanupConfirmed"]&&!(bool)observed["activeOwnerOutstanding"],"numeric helper scopes finished with confirmed ownership cleanup");
                    }
                    Check(ClipperHelperAdmission.Config==null,"helper proof admission disposed");
                    Check(RuntimeFactory.Shutdown(),"owned helper process stopped before Editor exit");
                    report["helperAfterDispose"]=ClipperHelperAdmission.CaptureReport();
                }
                else Run();
                report["status"]="passed";report["outcome"]=(bool)report["expectedOldFailure"]?"specific-old-failure-reproduced":"focused-after-fix-checks-passed";code=0;
            }
            catch(Exception e){failure=e;report["error"]=e.ToString();Debug.LogException(e);}
            finally
            {
                if(helper&&RuntimeFactory.HasActiveOwner){report["ownedHelperCleanupOnFailure"]=RuntimeFactory.Shutdown();}
                bool restored=GameSession.SuppressAutomaticLaunch==suppressed&&Physics.simulationMode==physicsMode&&Time.fixedDeltaTime==delta&&Time.timeScale==scale&&ClipperHelperAdmission.Config==null;
                report["settingsAndProofRestored"]=restored;if(!restored){report["status"]="failed";code=1;}
                report["checks"]=checks;report["phases"]=phases;report["endedUtc"]=DateTime.UtcNow.ToString("O");
                if(output!=null&&!File.Exists(output))File.WriteAllText(output,report.ToString());
                EditorApplication.Exit(code);
            }
        }
    }
}
