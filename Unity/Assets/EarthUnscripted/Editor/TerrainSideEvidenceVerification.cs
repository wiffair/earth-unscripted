using System;using System.IO;using Newtonsoft.Json.Linq;using EarthUnscripted;using UnityEngine;
public static class TerrainSideEvidenceVerification
{
 static int count;static string nonce="0123456789abcdef0123456789abcdef",output=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaSmoke-"+nonce));
 static string[] Args(params string[] tail){var a=new System.Collections.Generic.List<string>{"app",TerrainSideEvidenceAdmission.Flag,"/private/tmp/config.json","-earthUnscriptedBetaSmoke",nonce};a.AddRange(tail);return a.ToArray();}
 static JObject Config()=>JObject.Parse("{\"schema\":1,\"nonce\":\""+nonce+"\",\"verificationOutput\":\""+output+"\",\"chunks\":[{\"x\":245,\"z\":-229}],\"captures\":[{\"id\":\"approach\",\"metres\":1,\"toleranceMetres\":1,\"nearMetres\":100,\"near\":[15710,12,-14654],\"probes\":[{\"id\":\"gap\",\"kind\":\"ray\",\"origin\":[15710,11,-14654],\"direction\":[1,0,0],\"distance\":0.5}]}]}");
 static void Reject(Action work,string name){try{work();throw new Exception("accepted "+name);}catch(Exception e)when(e is InvalidDataException||e is Newtonsoft.Json.JsonException){count++;}}
 static void Mutate(Action<JObject> change,string name){var c=Config();change(c);Reject(()=>TerrainSideEvidenceAdmission.Parse(c.ToString(),nonce,output),name);}
 public static void Run()
 {
 count=0;
 bool Presentation(bool camera=true,bool view=true,float eyeX=0,float viewportWidth=1920)=>TerrainSideEvidence.NormalPresentation(camera,view,2,false,false,false,false,new Vector3(eyeX,1,0),new Vector3(0,1,0),new Rect(0,0,viewportWidth,1080),1920,1080);
 if(!Presentation()||Presentation(camera:false)||Presentation(view:false)||Presentation(eyeX:.01f)||Presentation(viewportWidth:960))throw new Exception("normal presentation guard regression");count+=5;

 TerrainSideEvidenceAdmission.ValidateArguments(new[]{"app","-earthUnscriptedBenchmark"});count++;
 TerrainSideEvidenceAdmission.ValidateArguments(Args());count++;
 TerrainSideEvidenceAdmission.ValidateArguments(Args("-earthUnscriptedInternationalCache",Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaWorld-"+nonce)));count++;
 foreach(var flag in new[]{"-earthUnscriptedSharedProfile","-earthUnscriptedBenchmark","-earthUnscriptedBeta33Acceptance","-earthUnscriptedQualityProof","-earthUnscriptedSustainedAcceptance","-earthUnscriptedUnknown"})Reject(()=>TerrainSideEvidenceAdmission.ValidateArguments(Args(flag)),flag);
 Reject(()=>TerrainSideEvidenceAdmission.ValidateArguments(Args(TerrainSideEvidenceAdmission.Flag,"/private/tmp/other.json")),"duplicate flag");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateArguments(Args("-earthUnscriptedBetaSmoke",nonce)),"duplicate smoke");
 string data=Path.Combine(output,"BetaData"),cache=Path.Combine(output,"AutomaticWorldCache");
 TerrainSideEvidenceAdmission.ValidateSessionPaths(Args(),true,true,output,data,cache);count++;
 string privateCache=Path.Combine(Path.GetTempPath(),"EarthUnscriptedBetaWorld-"+nonce);
 TerrainSideEvidenceAdmission.ValidateSessionPaths(Args("-earthUnscriptedInternationalCache",privateCache),true,true,output,data,privateCache);count++;
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args(),false,true,output,data,cache),"nonbeta");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args(),true,false,output,data,cache),"nonowner");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args(),true,true,output+"-bad",data,cache),"nonexact output");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args(),true,true,output,data+"-shared",cache),"nonprivate profile");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args(),true,true,output,data,"/private/tmp/shared-cache"),"nonprivate cache");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args("-earthUnscriptedInternationalCache","/private/tmp/EarthUnscriptedBetaWorld-00000000000000000000000000000000"),true,true,output,data,privateCache),"wrong cache nonce");
 Reject(()=>TerrainSideEvidenceAdmission.ValidateSessionPaths(Args("-earthUnscriptedInternationalCache",privateCache),true,true,output,data,cache),"actual cache identity mismatch");
 var valid=TerrainSideEvidenceAdmission.Parse(Config().ToString(),nonce,output);count++;
 Mutate(c=>((JObject)c["chunks"][0]).Remove("z"),"missing chunk coordinate");Mutate(c=>{c["SCHEMA"]=c["schema"];((JObject)c).Remove("schema");},"case alias");
 Mutate(c=>c["nonce"]="bad","nonce");Mutate(c=>c["verificationOutput"]="/private/tmp/elsewhere","output");Mutate(c=>c["arbitraryFile"]="/tmp/no","unknown property");
 Mutate(c=>((JArray)c["chunks"]).Add(c["chunks"][0].DeepClone()),"duplicate chunk");
 Mutate(c=>c["chunks"]=new JArray(new JObject{["x"]=1,["z"]=1},new JObject{["x"]=2,["z"]=2},new JObject{["x"]=3,["z"]=3}),"third chunk");
 Mutate(c=>c["captures"][0]["metres"]=double.NaN,"nonfinite metres");Mutate(c=>c["captures"][0]["toleranceMetres"]=10,"window cap");
 Mutate(c=>c["captures"][0]["near"]=new JArray(0,0,0),"remote capture");
 Mutate(c=>c["captures"][0]["probes"][0]["distance"]=21,"long probe");Mutate(c=>c["captures"][0]["probes"][0]["origin"]=new JArray(0,0,0),"remote probe");
 Mutate(c=>c["captures"][0]["probes"][0]["direction"]=new JArray(0,0,0),"zero direction");
 Mutate(c=>c["captures"][0]["probes"][0]["expectation"]="hit","missing authority");
 Mutate(c=>c["captures"][0]["probes"][0]["kind"]="headroom","nonup headroom");
 Mutate(c=>c["captures"][0]["id"]="../../out","path ID");
 Reject(()=>TerrainSideEvidenceAdmission.Parse(Config().ToString()+"{}",nonce,output),"trailing json");
 Reject(()=>TerrainSideEvidenceAdmission.Parse("{\"schema\":1,\"schema\":1}",nonce,output),"duplicate json key");
 Reject(()=>TerrainSideEvidenceAdmission.Parse(new string(' ',32769),nonce,output),"byte cap");
 var cap=Config();var probes=(JArray)cap["captures"][0]["probes"];for(int i=1;i<17;i++){var p=probes[0].DeepClone();p["id"]="probe-"+i;probes.Add(p);}Reject(()=>TerrainSideEvidenceAdmission.Parse(cap.ToString(),nonce,output),"probe cap");
 Debug.Log("PASS "+count+" pure admission/presentation cases; no Unity/native execution");
 }
}
