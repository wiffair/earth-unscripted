using System;using System.IO;using Newtonsoft.Json.Linq;
namespace EarthUnscripted.Editor
{
 public static class BertEnduranceContracts
 {
  static int checks;static void Need(bool b,string s){checks++;if(!b)throw new Exception(s);}static void Refuse(string[] a){bool rejected=false;try{BertCircuitPractice.ParseLapGoal(a);}catch(ArgumentException){rejected=true;}Need(rejected,"Invalid additional lap count accepted");}
  public static void Run()
  {
   string flag=BertCircuitPractice.LapsFlag;Need(BertCircuitPractice.ParseLapGoal(Array.Empty<string>())==3,"Original3lap run changed");Need(BertCircuitPractice.ParseLapGoal(new[]{flag,"20"})==20,"20additional laps not accepted");Refuse(new[]{flag,"0"});Refuse(new[]{flag,"21"});Refuse(new[]{flag});Refuse(new[]{flag,"twenty"});Refuse(new[]{flag,"20",flag,"3"});Need(BertCircuitPractice.ParseResume(new[]{BertCircuitPractice.ResumeFlag}),"Continuation failed to request saved Bert");Need(!BertCircuitPractice.ParseResume(Array.Empty<string>()),"Fresh default imported knowledge");bool duplicate=false;try{BertCircuitPractice.ParseResume(new[]{BertCircuitPractice.ResumeFlag,BertCircuitPractice.ResumeFlag});}catch(ArgumentException){duplicate=true;}Need(duplicate,"Ambiguous resume flags accepted");File.WriteAllText(Environment.GetEnvironmentVariable("TIMEONLY_ASSEMBLY_OUTPUT")+"-bert-endurance-checks.json",new JObject{["passed"]=true,["checks"]=checks,["originalDefaultLaps"]=3,["requestedAdditionalLaps"]=20,["retainedCheckpointRequired"]=true}.ToString());
  }
 }
}
