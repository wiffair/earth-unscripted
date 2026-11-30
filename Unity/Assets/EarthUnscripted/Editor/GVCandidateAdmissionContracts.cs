using System;using System.IO;using Newtonsoft.Json.Linq;using UnityEditor;
namespace EarthUnscripted.Editor
{
 public static class GVCandidateAdmissionContracts
 {
  public static void Run()
  {
   int checks=0;JObject result;int code=1;
   try
   {
    void Need(bool ok,string message){checks++;if(!ok)throw new InvalidOperationException(message);}
    string[] Good()=>new[]{DeveloperCandidateAdmission.Flag,"-earthUnscriptedPrivateProductRoot","/declared/private","-earthUnscriptedBetaSmoke",Guid.NewGuid().ToString("N"),"-earthUnscriptedSharedProfile",Guid.NewGuid().ToString("N")};
    void Rejected(string[] args,bool beta=true,bool requested=true,bool active=true){bool refused=false;try{DeveloperCandidateAdmission.Validate(args,beta,requested,active);}catch(InvalidDataException){refused=true;}Need(refused,"Malformed/conflicting candidate request must be refused");}
    DeveloperCandidateAdmission.Validate(Good(),true,true,true);Need(true,"Explicit private candidate admitted");
    Rejected(Good(),false);Rejected(Good(),true,false);Rejected(Good(),true,true,false);Rejected(new[]{DeveloperCandidateAdmission.ProofFlag});
    foreach(string conflict in new[]{DeveloperCandidateAdmission.Flag,"-earthUnscriptedSilverstoneComparison","-earthUnscriptedBetaStartupSmoke","-earthUnscriptedBenchmarkDrives","-earthUnscriptedUnknownDriver","-earthUnscriptedBetaSmoke","-earthUnscriptedSharedProfile"})Rejected(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(Good(),new[]{conflict})));
    Rejected(new[]{DeveloperCandidateAdmission.Flag});
    var proof=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(Good(),new[]{DeveloperCandidateAdmission.ProofFlag}));DeveloperCandidateAdmission.Validate(proof,true,true,true);Need(true,"Automated candidate proof admitted only inside exact private recipe");
    for(int bits=0;bits<32;bits++){bool candidate=(bits&1)!=0,automated=(bits&2)!=0,beta=(bits&4)!=0,owns=(bits&8)!=0,privateRoot=(bits&16)!=0;Need(DeveloperCandidateAdmission.CanSendMotors(candidate,automated,beta,owns,privateRoot)==(bits==29),"Only interactive admitted owner can add motor permission");}
    result=new JObject{["status"]="passed",["checks"]=checks,["scope"]="Pure candidate-mode conflict and motor-permission matrix; unchanged private-product/path/session admission remains independently required. No filesystem/profile/device mutation."};code=0;
   }
   catch(Exception e){result=new JObject{["status"]="failed",["checks"]=checks,["error"]=e.ToString()};}
   var args2=Environment.GetCommandLineArgs();int at=Array.IndexOf(args2,"-earthUnscriptedGVReport");File.WriteAllText(at>=0?args2[at+1]:Path.Combine(Path.GetTempPath(),"earth33-GV-candidate-admission-result.json"),result.ToString());EditorApplication.Exit(code);
  }
 }
}
