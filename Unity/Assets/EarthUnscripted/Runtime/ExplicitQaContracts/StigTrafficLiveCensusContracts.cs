using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.VehiclePopulation;

namespace EarthUnscripted
{
    // Explicit private QA seam only; not part of the runtime traffic patch and
    // never installed automatically. Executes ONE existing real queued callback
    // at a location admitted by the same actual production site selector.
    public sealed partial class GameSession
    {
        internal int DeferredSlotsForTrafficContract=>deferredAutomaticActors.Count;
        internal bool DispatchOneQueuedTrafficFactoryForContract()
        {
            if(!Menu||Time.timeScale!=0||!BootReady||deferredAutomaticActors.Count==0||
               !ReferenceEquals(World,automaticTrafficOwnerWorld)||!ReferenceEquals(Car,automaticTrafficOwnerPlayer))
                throw new InvalidOperationException("Paused genuine deferred current-owner cohort required");
            if(!TryDeferredAutomaticTrafficSite(out var site))return false;
            var factory=deferredAutomaticActors.Dequeue();factory(site);return true;
        }
    }
    // AUTHORED, NOT RUN. Runtime-assembly compilation is required for trusted
    // internal provenance access. No fake activation/seal/NoTraffic override.
    public static class StigTrafficLiveCensusContracts
    {
        static void Need(bool okay,string why){if(!okay)throw new InvalidOperationException("Live census contract: "+why);}
        static void Paused(GameSession owner)
        {Need(Application.isPlaying&&owner&&owner.Car&&owner.Menu&&Time.timeScale==0&&owner.Car.AbsoluteSpeed<.01f&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession,"actual paused disposable private session required");}
        static JObject Receipt(GameSession owner)
        {
            var population=owner.ActualVehicles;Need(population!=null,"actual population service");
            Need(population.TryReadCurrentTrafficCensus(out var members,out var noTraffic,out var receipt,out var reason),"current-live boundary: "+reason);
            return new JObject{["declaredNoTraffic"]=noTraffic,["receipt"]=receipt,["members"]=members.Count,["globalTargetBootSealed"]=population.Domain.TargetBootSealedForObservation,["genuinelyQueuedSlots"]=owner.DeferredSlotsForTrafficContract};
        }
        public static JObject OrdinaryDeclaredNoTraffic(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station)
        {
            Paused(owner);Need(!BenchmarkDrives.Active&&owner.Profile!=null&&!owner.Profile.ambientTraffic,"actual ordinary ambientOFF boot required");
            var receipt=Receipt(owner);Need((bool)receipt["declaredNoTraffic"]&&(int)receipt["members"]==1&&(int)receipt["genuinelyQueuedSlots"]==0,"captured player-only declaration with no patrol or queued traffic");
            var input=StigTrafficFactoryBoundaryContracts.RecordActualFactoryInput(owner,driver,plan,station);
            Need(driver.TrafficSafety.DeclaredNoTraffic==true&&driver.TrafficSafety.CensusReceipt.Contains("no-patrol"),"ordinary Step consumes explicit declared current census");
            receipt["ordinaryInput"]=input;return receipt;
        }
        public static JObject FormalDeclaredNoTraffic(GameSession owner,StigRoadDriverV2 driver,BenchmarkEndurance plan,float station)
        {
            Paused(owner);Need(BenchmarkDrives.Active&&!BenchmarkDrives.LiveTraffic,"actual formal LiveTraffic=false source choice required");
            var receipt=Receipt(owner);Need((bool)receipt["declaredNoTraffic"]&&(int)receipt["members"]==1&&(int)receipt["genuinelyQueuedSlots"]==0,"captured formal player-only/no-patrol cohort");
            float target=plan.StigPreviewTarget(station);bool ready=plan.TryLane(station,out var lane),aimReady=plan.Aim(station+driver.LookAheadMetres(owner.Car.AbsoluteSpeed),out var aim);Need(ready&&aimReady,"actual formal producer lane/aim");
            var route=BenchmarkEndurance.Guide;var forward=route.PlanarForward(station);float heading=Vector3.SignedAngle(owner.Car.Body.rotation*Vector3.forward,forward,Vector3.up)*Mathf.Deg2Rad,line=Vector3.Dot(owner.Car.Body.position-lane,Vector3.Cross(Vector3.up,forward).normalized);
            float oldSteer=owner.Input.Steer,oldGas=owner.Input.Throttle,oldBrake=owner.Input.Brake,oldHand=owner.Input.Handbrake;
            try{driver.Step(owner,aim,target,true,heading,line,0,0,.01f,0,plan.TrafficPreview,plan.TrafficRoute);Need(driver.LastCommand.Target>0&&driver.TrafficSafety.DeclaredNoTraffic==true,"genuine BenchmarkEndurance/formal Step receives positive clear-road target");}
            finally{owner.Input.Steer=oldSteer;owner.Input.Throttle=oldGas;owner.Input.Brake=oldBrake;owner.Input.Handbrake=oldHand;}
            receipt["formalTarget"]=driver.LastCommand.Target;return receipt;
        }
        public static JObject GenuinePartialCohort(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station)
        {
            Paused(owner);var receipt=Receipt(owner);
            Need(!(bool)receipt["declaredNoTraffic"]&&!(bool)receipt["globalTargetBootSealed"]&&(int)receipt["members"]>=1&&(int)receipt["members"]<26&&(int)receipt["genuinelyQueuedSlots"]>0,"genuine supported-site scarcity, existing actors and deferred slots required");
            receipt["ordinaryInput"]=StigTrafficFactoryBoundaryContracts.RecordActualFactoryInput(owner,driver,plan,station);
            Need(driver.LastCommand.Target>0&&!owner.ActualVehicles.Domain.TargetBootSealedForObservation,"current clear request stays positive without fabricating global target seal");return receipt;
        }
        public static IEnumerator GenuineDeferredAppearance(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station,Action<JObject> retain)
        {
            Paused(owner);var before=Receipt(owner);Need((int)before["genuinelyQueuedSlots"]>0,"actual queued production slot required");
            Need(owner.DispatchOneQueuedTrafficFactoryForContract(),"no genuine supported off-camera site available; setup inconclusive, never substitute coordinates");
            bool live=owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out _,out _,out var pending);
            Need(!live&&pending=="ActualRosterMutationPending","real newly committed actor remains refused until actual deferred layout validation");
            for(int i=0;i<4;i++)yield return null;
            var after=Receipt(owner);Need((int)after["members"]==(int)before["members"]+1&&(int)after["genuinelyQueuedSlots"]==(int)before["genuinelyQueuedSlots"]-1,"actual factory commit grows census before the next physical simulation");
            var input=StigTrafficFactoryBoundaryContracts.RecordActualFactoryInput(owner,driver,plan,station);Need(driver.LastCommand.Target>0,"valid clear source scene releases after real layout validation");
            retain?.Invoke(new JObject{["before"]=before,["pendingReason"]=pending,["after"]=after,["input"]=input,["scope"]="One explicit production queued-factory dispatch while paused; lifecycle/input proof only, not physical stopping"});
        }
        // Run only in a disposable case that will be discarded afterwards.
        public static JObject ActualRetirement(GameSession owner,TrafficCar actor)
        {
            Paused(owner);Need(actor&&actor.Session==owner,"actual owned traffic actor required");var before=Receipt(owner);var population=owner.ActualVehicles;
            population.BeginRetirement(actor.gameObject);Need(!population.TryReadCurrentTrafficCensus(out _,out _,out _,out var pending)&&pending=="ActualRosterMutationPending","active retiring actor cannot disappear from observation");
            actor.gameObject.SetActive(false);population.ObserveInactiveOrDestroyed(actor.gameObject);var after=Receipt(owner);Need((int)after["members"]==(int)before["members"]-1,"actual inactive/destroyed retirement removes its collision membership");
            return new JObject{["before"]=before,["pending"]=pending,["after"]=after};
        }
        public static IEnumerator ActualShapeMutation(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station,Action<JObject> retain)
        {
            Paused(owner);var car=owner.Car;var box=car.GetComponent<BoxCollider>();Need(box,"actual registered chassis required");
            var original=box.size;var before=driver.TrafficSafety.ReadRegisteredHullForContract(owner,car);JObject changed=null;
            try
            {
                VehiclePopulationHooks.ShapeWillChange(car);box.size=original+Vector3.right*.05f;
                Need(!owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out _,out _,out var pending)&&pending=="ActualRosterMutationPending","actual mutation hook refuses until existing phase validates new physical layout");
                for(int i=0;i<4;i++)yield return null;
                changed=driver.TrafficSafety.ReadRegisteredHullForContract(owner,car);
                Need((int)changed["memberShapeRevision"]>(int)before["memberShapeRevision"],"real factory shape revision consumed");
                StigTrafficFactoryBoundaryContracts.RecordActualFactoryInput(owner,driver,plan,station);Need(driver.LastCommand.Target>0,"ordinary clear request releases after actual phase validation");
            }
            finally{box.size=original;VehiclePopulationHooks.ShapeWillChange(car);}
            for(int i=0;i<4;i++)yield return null;
            retain?.Invoke(new JObject{["before"]=before,["changed"]=changed,["restoredCensus"]=Receipt(owner),["scope"]="Actual registered chassis mutation/phase observer only while paused; no physics acceptance"});
        }
        // Deliberately poisons this disposable owner via its REAL Awake hook.
        // No clearing is provided; root must discard the whole case afterwards.
        public static JObject UnreservedActiveCreationRefuses(GameSession owner)
        {
            Paused(owner);var root=new GameObject("Unreserved active traffic contract");UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,owner.gameObject.scene);
            try
            {root.AddComponent<TrafficCar>();Need(!owner.ActualVehicles.TryReadCurrentTrafficCensus(out _,out _,out _,out var reason),"real unreserved active Awake must poison/refuse");return new JObject{["refusal"]=reason,["caseMustBeDiscarded"]=true};}
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
        public static JObject DomainLifecycleOnly()
        {
            // Actual domain state machine, not real-world/activation admission.
            // The production SessionVehiclePopulation boundary is tested above.
            var unspecified=new ActualVehicleRosterDomain(false,false,true);Need(!unspecified.TryReadTrafficObservationMembers(out _,out _),"empty unactivated/missing-player domain is not a safe empty census");
            var noTraffic=new ActualVehicleRosterDomain(false,false,false);object onlyPlayer=new object();
            using(var factory=noTraffic.BeginFactory("player",ActualVehicleRosterDomain.Role.Player)){factory.Observe(onlyPlayer);factory.CommitObservedRoot();}
            noTraffic.ConfirmPhysicalLayout(onlyPlayer);Need(noTraffic.TryReadTrafficObservationMembers(out var playerOnly,out _)&&playerOnly.Count==1&&!noTraffic.TargetBootSealedForObservation,"current player-only membership remains independent of impossible police target seal; only session boundary can attest NoTraffic choice");
            var d=new ActualVehicleRosterDomain(false,false,true);object player=new object();
            using(var factory=d.BeginFactory("player",ActualVehicleRosterDomain.Role.Player)){factory.Observe(player);factory.CommitObservedRoot();}
            d.ConfirmPhysicalLayout(player);Need(!d.TargetBootSealedForObservation&&d.TryReadTrafficObservationMembers(out var initial,out _)&&initial.Count==1,"current committed member view does not fake all future target slots");
            object actor=new object();using(var factory=d.BeginFactory("traffic/0",ActualVehicleRosterDomain.Role.Traffic))
            {Need(!d.TryReadTrafficObservationMembers(out _,out var reason)&&reason=="FactoryPending","pending real ticket refuses even before root commit");factory.Observe(actor);factory.CommitObservedRoot();}
            Need(!d.TryReadTrafficObservationMembers(out _,out _),"new registered layout-pending member refuses");d.ConfirmPhysicalLayout(actor);
            Need(d.TryReadTrafficObservationMembers(out var grown,out _)&&grown.Count==2,"validated late member enters committed census");
            d.InvalidateShape(actor);Need(!d.TryReadTrafficObservationMembers(out _,out _),"actual shape mutation requires layout validation");d.ConfirmPhysicalLayout(actor);d.InvalidatePose(actor);
            Need(d.TryReadTrafficObservationMembers(out _,out _)&&d.Find(actor).ShapePending&&d.Find(actor).PosePending,"observation read leaves scoped pending flags untouched");
            d.BeginRetirement(actor);Need(!d.TryReadTrafficObservationMembers(out _,out _),"retirement pending refuses");d.ConfirmActualRetirement(actor);
            Need(d.TryReadTrafficObservationMembers(out var retired,out _)&&retired.Count==1&&!d.TargetBootSealedForObservation,"confirmed physical retirement shrinks live census without sealing targets");
            d.ObserveUnownedCreation();Need(!d.TryReadTrafficObservationMembers(out _,out _),"unobserved creation poison remains unavailable");
            return new JObject{["scope"]="Domain lifecycle only; no session boot activation, actual car, physics or native acceptance"};
        }
    }
}
