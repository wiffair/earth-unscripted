using System;
using System.IO;
using UnityEngine;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Editor {
public static class QaProjectionSwitchVerification {
 public static void Run(){
  string source="/local-archive/Documents/Codex/Car Game/Parallel Development/Tracks and Race Car/SourceNext/Data/CircuitProgramme/ElevationCandidates/AdmissionEvidence/SpielbergALS2023/spielberg.json";
  var region=JsonUtility.FromJson<GeoRegion>(File.ReadAllText(source));region.Prepare();var r=new RoutePath(region);int checks=0;var results=new JArray();
  void Check(bool pass,string label){if(!pass)throw new Exception("Projection qualification:"+label);checks++;results.Add(label);}
  var p=new Vector3(-503.128052f,43.73091f,373.168732f);var q=new Vector3(-503.166626f,43.7725945f,373.941467f);float a=r.Closest(p,out _,out _),b=r.Closest(q,out _,out _),m=Vector3.Distance(p,q);
  bool qualified=QaAdjacentProjectionSwitch.TryQualify(r,p,q,a,b,m,true,out var positive);File.WriteAllText("/private/tmp/earth33-BE-projection-positive-diagnostic.json",positive.ToString());Check(qualified,"actual216to217 hairpin switch qualified:"+positive.ToString());
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,p,q,a,b,m,false,out _),"physical pose failure cannot qualify");
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,q,p,b,a,m,true,out _),"reverse cannot qualify");
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,p,q,a,b+50,m,true,out _),"nonadjacent station cannot qualify");
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,p,q,a,b,m+1,true,out _),"movement mismatch rejected");
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,p,q,a,b-.5f,m,true,out _),"wrong station projection rejected");
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,p,q,float.NaN,b,m,true,out _),"nonfinite rejected");
  var outside=p+(p-r.At(a)).normalized*12;var outside2=q+(q-r.At(b)).normalized*12;float oa=r.Closest(outside,out _,out _),ob=r.Closest(outside2,out _,out _);
  Check(!QaAdjacentProjectionSwitch.TryQualify(r,outside,outside2,oa,ob,Vector3.Distance(outside,outside2),true,out _),"outside width cannot qualify");
  File.WriteAllText("/private/tmp/earth33-BE-projection-verification.json",new JObject{["checks"]=checks,["cases"]=results,["actualWitness"]=positive}.ToString());Debug.Log("QA ADJACENT PROJECTION PASS "+checks);
 }
}}
