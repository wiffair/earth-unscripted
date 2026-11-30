using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
namespace EarthUnscripted
{
    // Explicit private road-study damage-only intervention. Normal actors never initialize it.
    public static class BenchmarkDamageRepair
    {
        public const string Recipe="private-comparable-preserve-thermal-wear-damage-reset-v1";
        static bool initialized,enabled;static GameSession owner;static VehicleController actor;
        static string logPath,failure;static long incidents,completedRepairs;static JObject admittedPolicy;
        public static bool Failed{get;private set;}
        static void Need(bool yes,string why){if(!yes)throw new InvalidOperationException("Benchmark damage reset: "+why);}
        public static bool ValidatePolicy(JObject identity,bool privateOwned,string scenario)
        {
            var study=identity?["declaredSourceAndAdaptations"] as JObject;var option=study?["resetDamageImmediately"];
            if(option==null)return false;
            if(option.Type!=JTokenType.Boolean)throw new InvalidDataException("comparableStudy.resetDamageImmediately must be boolean");
            if(!(bool)option)return false;
            if(!privateOwned||
                (bool?)identity["trafficControlPolicy"]?["activeComparableStudy"]!=true||(bool?)identity["trafficControlPolicy"]?["ambientTrafficDeclaredOff"]!=true||
                (int?)study["schema"]!=1||((string)study["engine"]!="beta32"&&(string)study["engine"]!="beta33")||
                (scenario!="m4-m32"&&scenario!="bristol-wye"))
                throw new InvalidDataException("Damage reset requires actual admitted owned private comparable recorded-route study with traffic OFF");
            return true;
        }
        static bool NativePrivateOwned=>SinglePlayerBeta.Enabled&&SinglePlayerBeta.OwnsSession&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.VerificationOutput!=null;
        static bool ActualOwner(GameSession session,VehicleController car)=>session&&session.BootReady&&!session.BootFailed&&!session.PreparingStart&&session.Profile!=null&&session.Profile.garage?.Active!=null&&
            session.Car==car&&car&&car.PhysicalModelActive&&car.Metrics.Model==0&&!car.NetworkDriven&&!car.Replica&&session.Input&&car.Input==session.Input&&ReferenceEquals(session.Input.Profile,session.Profile)&&
            session.Network!=null&&!session.Network.Active&&!session.IsRenting&&UnityEngine.Object.FindFirstObjectByType<GameSession>()==session;
        public static void Initialize(GameSession session)
        {
            Need(!initialized,"one eager initialization per benchmark player");
            try
            {
                var identity=ComparableRoadStudy.Identity;
                bool requested=ValidatePolicy(identity,NativePrivateOwned,ComparableRoadStudy.Active?BenchmarkDrives.Scenario:null);
                initialized=true;admittedPolicy=identity==null?null:(JObject)identity.DeepClone();enabled=requested;
                if(!enabled)return;
                Need(ComparableRoadStudy.Active&&NativePrivateOwned&&ActualOwner(session,session?session.Car:null),"actual current owned private main Brook/input/profile, no LAN/rental/replica required");
                owner=session;actor=session.Car;logPath=Path.Combine(SinglePlayerBeta.VerificationOutput,"benchmark-damage-events.jsonl");
                Need(Directory.Exists(SinglePlayerBeta.VerificationOutput)&&!File.Exists(logPath)&&!Directory.Exists(logPath),"fresh journal inside actual private smoke output required");
                actor.CaptureBenchmarkDamageState(); // Validate finite actual initial body/tyres before accepting policy.
                Append(logPath,new JObject{["event"]="policy-enabled",["recipe"]=Recipe,["actualSourceStudy"]=admittedPolicy.DeepClone(),["incidentsObserved"]=0,["repairsCompleted"]=0,["initialState"]=actor.CaptureBenchmarkDamageState(),["scope"]="Damage-only repair; temperature/wear/specification and whole motion remain live. No fuel system is modeled; no fuel refill is performed."});
                if(actor.HasBenchmarkRepairableDamage())CompleteMutation(actor,"initial-existing-damage",actor.CaptureBenchmarkDamageState(),new JObject{["qualification"]="Actual pre-drive damage state; retained and repaired only after enabled-policy journal admission."});
            }
            catch(Exception error){FailClosed(error);throw;}
        }
        // Hooks are strict NO-OP before eager initialization, and for every unrelated/normal actor.
        internal static JObject CaptureBeforeMutation(VehicleController car)
        {if(!initialized||!enabled||actor!=car)return null;try{ThrowIfFailed();Need(NativePrivateOwned&&ActualOwner(owner,car),"damage actor ownership changed");return car.CaptureBenchmarkDamageState();}catch(Exception error){FailClosed(error);throw;}}
        internal static void CompleteMutation(VehicleController car,string kind,JObject before,JObject evidence)
        {
            if(before==null||!initialized||!enabled||actor!=car)return;
            try
            {
                ThrowIfFailed();Need(NativePrivateOwned&&ActualOwner(owner,car),"registered actual private damage owner changed");
                long id=++incidents;
                ApplyWithJournal(car,id,kind,before,evidence,row=>Append(logPath,row));
                completedRepairs++;
            }
            catch(Exception error){FailClosed(error);throw;}
        }
        // Same transaction exercised by explicit Editor contracts AFTER separate policy validation.
        // It does not admit actors; only the registered production path above calls it at runtime.
        internal static void ApplyWithJournal(VehicleController car,long id,string kind,JObject before,JObject evidence,Action<JObject> write)
        {
            Need(car&&write!=null&&before!=null,"complete actual incident and durable writer required");
            var damaged=car.CaptureBenchmarkDamageState();var preserved=car.CaptureBenchmarkPreservedState();
            write(new JObject{["event"]="actual-damage-before-reset",["incident"]=id,["kind"]=kind,["fixedSimulationSeconds"]=Time.fixedTimeAsDouble,["wallRealtimeSeconds"]=Time.realtimeSinceStartupAsDouble,["cause"]=evidence?.DeepClone(),["beforeMutation"]=before.DeepClone(),["damagedBeforeRepair"]=damaged,["evidenceScope"]="Actual source impact/failure event before any reset; collision impulse, notifications and landing evidence are retained, not cleared."});
            // Never mutate before the complete failed-state row is durably appended.
            car.RepairBenchmarkDamageOnly();
            var after=car.CaptureBenchmarkDamageState();
            Need(JToken.DeepEquals(preserved,car.CaptureBenchmarkPreservedState()),"partial repair altered motion/input/setup/thermal/wear/evidence channels");
            Need(!car.HasBenchmarkRepairableDamage(),"damage/puncture/gas-loss reset incomplete");
            write(new JObject{["event"]="damage-reset-applied",["incident"]=id,["kind"]=kind,["fixedSimulationSeconds"]=Time.fixedTimeAsDouble,["afterRepair"]=after,["preservedChannelsVerified"]=true,["scope"]="Damage0, visual dent repair, puncturefalse/gasFraction1 only; no thermal/wear/specification/motion/landing-history reset. Gauge pressure follows preserved current temperature and restored gas."});
        }
        internal static void Append(string path,JObject row)
        {
            byte[] bytes=new UTF8Encoding(false,true).GetBytes(row.ToString(Newtonsoft.Json.Formatting.None)+"\n");
            using(var stream=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read)){stream.Write(bytes,0,bytes.Length);stream.Flush(true);}
        }
        static void FailClosed(Exception error)
        {
            Failed=true;failure=error.ToString();
            if(owner)
            {
                if(owner.Input){owner.Input.Throttle=0;owner.Input.Brake=owner.Input.Handbrake=1;}
                try{owner.SetMenu(true);}catch(Exception pause){failure+="\nPause failure: "+pause;Time.timeScale=0;}
                owner.Notify("Benchmark stopped: damage journal/repair failed");
            }
            Debug.LogError("Benchmark damage journal/repair FAILED; run cannot pass. A durable pre-repair row may exist and repair may have applied before a later failure; do not roll back or discard evidence. "+failure);
        }
        public static void ThrowIfFailed(){if(Failed)throw new InvalidOperationException("Benchmark damage intervention failed; run invalid: "+failure);}
        public static JObject Diagnostic()=>new JObject{["recipe"]=Recipe,["initialized"]=initialized,["enabled"]=enabled,["incidentsObserved"]=incidents,["repairsCompleted"]=completedRepairs,["damageFreeRun"]=incidents==0,["failed"]=Failed,["failure"]=failure,["localJournal"]=logPath,["scope"]="Private logged damage-only intervention. A completed drive with repaired incidents is not a damage-free physical run. Missing post-row after durable pre-row is repair-uncertain and invalid, never silently accepted."};
    }
}
