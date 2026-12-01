using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
using EarthUnscripted.VehiclePopulation;

namespace EarthUnscripted
{
    // AUTHORED ONLY. Compile explicitly with the runtime assembly for internal
    // provenance access. Root invokes serially in a disposable paused private
    // candidate session. No installer, auto-run, editor executeMethod or claim of
    // actual braking/mapped traversal/performance is supplied here.
    public static class StigTrafficFactoryBoundaryContracts
    {
        static void Need(bool okay,string why){if(!okay)throw new InvalidOperationException("Traffic factory contract: "+why);}
        static void Paused(GameSession owner)
        {Need(Application.isPlaying&&owner&&owner.Car&&owner.Menu&&Time.timeScale==0&&owner.Car.AbsoluteSpeed<.01f&&PrivateBetaProductRoot.Active&&SinglePlayerBeta.OwnsSession,"root-owned paused disposable private actual session required");}
        static string Id(Collider c)=>c.GetEntityId().ToString();
        static JObject Part(JObject hull,string id)
        {foreach(JObject part in (JArray)hull["parts"])if((string)part["id"]==id)return part;throw new InvalidOperationException("Actual registered part missing: "+id);}
        static Vector3 V(JToken value)=>new Vector3((float)value[0],(float)value[1],(float)value[2]);
        static void Step(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station,StigTrafficLanePreview snapshot,StigTrafficRouteBinding expected)
        {
            var car=owner.Car;Need(owner.CurrentRoad!=null,"wait for the ordinary current-source-road observation before paused Step contracts");bool laneReady=plan.TryLane(station,out var lane),aimReady=plan.TryLane(station+driver.LookAheadMetres(car.AbsoluteSpeed),out var aim);Need(laneReady&&aimReady,"actual admitted caller lane and aim");
            var forward=Vector3.ProjectOnPlane(car.Body.rotation*Vector3.forward,Vector3.up).normalized;
            var route=plan.Guide.PlanarForward(station);float heading=Vector3.SignedAngle(forward,route,Vector3.up)*Mathf.Deg2Rad;
            float line=Vector3.Dot(car.Body.position-lane,Vector3.Cross(Vector3.up,route).normalized);
            float span=Mathf.Max(2,car.Metrics.Wheelbase),curvature=Vector3.SignedAngle(plan.Guide.PlanarForward(station-span),plan.Guide.PlanarForward(station+span),Vector3.up)*Mathf.Deg2Rad/(2*span);
            var oldSteer=owner.Input.Steer;var oldGas=owner.Input.Throttle;var oldBrake=owner.Input.Brake;var oldHand=owner.Input.Handbrake;
            try{driver.Step(owner,aim,plan.PreviewTarget(station),true,heading,line,curvature,0,.01f,0,snapshot,expected);}
            finally{owner.Input.Steer=oldSteer;owner.Input.Throttle=oldGas;owner.Input.Brake=oldBrake;owner.Input.Handbrake=oldHand;}
        }
        // Root calls once after each genuine six-car factory/setup has settled.
        // This intentionally requires a positive clear-road request for Hekla;
        // rewriting its expected target to0 cannot make the fixture succeed.
        public static JObject RecordActualFactoryInput(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station)
        {
            Paused(owner);plan.PreviewTarget(station);Step(owner,driver,plan,station,plan.TrafficPreview,plan.TrafficRoute);
            Need(driver.LastCommand.Target>0,"actual fresh clear-road car must receive nonzero ordinary request: "+driver.TrafficSafety.Reason);
            var hull=driver.TrafficSafety.ReadRegisteredHullForContract(owner,owner.Car);int active=0,mesh=0;
            foreach(JObject part in (JArray)hull["parts"])if((bool)part["active"]){active++;if((string)part["type"]=="MeshCollider")mesh++;}
            int model=owner.Car.Metrics.Model;string import=model>=ImportedVehicleCatalogue.BuiltInCount?ImportedVehicleCatalogue.Get(model).Settings.Id:null;
            if(model==3)Need(active>=5,"actual race chassis and four physical wheel boxes participate");
            if(import=="earthunscripted.hekla-formula-offroad")Need(mesh==4&&active>=5,"all four genuine active Hekla physical cylinders participate");
            return new JObject{["model"]=model,["import"]=import,["ordinaryTargetMps"]=driver.LastCommand.Target,["hull"]=hull,["qualification"]="Actual factory inventory and production Step inputs only; no physics step or braking-distance acceptance"};
        }
        public static void RequireSixFactoryInputs(IReadOnlyList<JObject> records)
        {
            Need(records!=null&&records.Count==6,"six separately executed actual factory records required");var builtins=new HashSet<int>();var imports=new HashSet<string>();
            for(int i=0;i<records.Count;i++)
            {var r=records[i];Need((double)r["ordinaryTargetMps"]>0,"every actual supported car has positive clear-road request");int model=(int)r["model"];if(model<4)Need(builtins.Add(model),"distinct built-in factory");else Need(imports.Add((string)r["import"]),"distinct admitted imported factory");}
            Need(builtins.Count==4&&imports.Contains("earthunscripted.vw-splittie")&&imports.Contains("earthunscripted.hekla-formula-offroad"),"Brook/Meridian/Summit/Apex/VW/Hekla coverage");
        }
        public static JObject RegisteredSupplementAndAncestor(GameSession owner,StigRoadDriverV2 driver)
        {
            Paused(owner);var car=owner.Car;var safety=driver.TrafficSafety;var before=safety.ReadRegisteredHullForContract(owner,car);
            var parent=new GameObject("Traffic contract intermediate parent");parent.transform.SetParent(car.transform,false);
            var child=new GameObject("Traffic contract registered supplement");child.transform.SetParent(parent.transform,false);child.transform.localPosition=Vector3.right*6;
            var box=child.AddComponent<BoxCollider>();box.size=Vector3.one;
            try
            {
                ActualVehiclePhysicalLayout.RecordSupplemental(car.transform,box);
                var added=safety.ReadRegisteredHullForContract(owner,car);Need(((JArray)added["parts"]).Count==((JArray)before["parts"]).Count+1,"new registered shape immediately appears in complete inventory");
                Need((int)added["inventoryReads"]>(int)before["inventoryReads"],"real layout revision triggers bounded inventory rebind");
                var oldPart=Part(added,Id(box));parent.transform.localPosition+=Vector3.right*2;
                var moved=safety.ReadRegisteredHullForContract(owner,car);var newPart=Part(moved,Id(box));
                Need((int)moved["inventoryReads"]==(int)added["inventoryReads"],"intermediate ancestor pose refresh does not rebuild registration");
                Need(Mathf.Abs(V(newPart["localMin"]).x-V(oldPart["localMin"]).x-2)<.001f,"unchanged child local pose still observes its moving ancestor");
                return new JObject{["before"]=before,["registered"]=added,["ancestorMoved"]=moved};
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
                // Existing real factory entry point retires destroyed supplement
                // references and increments only the observation inventory revision.
                ActualVehiclePhysicalLayout.RecordChassis(car.GetComponent<BoxCollider>(),car.Metrics.Model);
            }
        }
        public static JObject MutableRaceOrHeklaWheel(GameSession owner,StigRoadDriverV2 driver)
        {
            Paused(owner);var car=owner.Car;var safety=driver.TrafficSafety;Transform wheel;VehicleObstacleWheels obstacle=null;
            if(car.Metrics.Model==3)wheel=car.transform.Find("Race wheel collision0");
            else
            {obstacle=car.GetComponentInChildren<VehicleObstacleWheels>();Need(obstacle,"actual Hekla physical wheel factory required");wheel=obstacle.transform.Find("Off-road tyre contact 1");}
            Need(wheel,"actual mutable physical wheel exists");var collider=wheel.GetComponent<Collider>();var pos=wheel.localPosition;var rotation=wheel.localRotation;var scale=wheel.localScale;
            var before=safety.ReadRegisteredHullForContract(owner,car);var oldPart=Part(before,Id(collider));
            try
            {
                if(car.Metrics.Model==3)VehicleGeometry.FollowRaceWheelCollider(car.transform,3,0,pos.y+.12f);
                else obstacle.Follow(1,pos.y+.12f,18,.72f);
                var changed=safety.ReadRegisteredHullForContract(owner,car);var newPart=Part(changed,Id(collider));
                Need((int)changed["inventoryReads"]==(int)before["inventoryReads"],"actual dynamic wheel movement reuses inventory and corner buffers");
                Need((V(newPart["localMin"])-V(oldPart["localMin"])).magnitude>.05f,"actual suspension/steering/radius scale changes observation envelope");
                Need((string)newPart["id"]==(string)oldPart["id"],"same physical collider reference retained");return new JObject{["before"]=before,["changed"]=changed};
            }
            finally{wheel.localPosition=pos;wheel.localRotation=rotation;wheel.localScale=scale;}
        }
        // Root installs through the real Assist.Begin API with plan.Guide. It
        // wraps genuine existing preview acquisition, caches by source identity,
        // and preserves observation ages rather than making old samples fresh.
        public static Func<float,float,StigRoadAssist.LaneObservation> AdmittedAssistObserver(StigRoadAssist assist,DeveloperRoadPlan plan)
        {
            StigTrafficLanePreview lastSource=null,adopted=null;StigTrafficRouteBinding lastBinding=null;
            return (station,look)=>
            {
                float target=plan.PreviewTarget(station);bool ready=plan.TryLane(station,out var lane),aimReady=plan.TryLane(station+look,out var aim);
                if(!ReferenceEquals(lastSource,plan.TrafficPreview)||!ReferenceEquals(lastBinding,assist.TrafficRoute))
                {lastSource=plan.TrafficPreview;lastBinding=assist.TrafficRoute;adopted=lastBinding.AdoptAdmittedPreview(lastSource);}
                return new StigRoadAssist.LaneObservation{Ready=ready&&aimReady,Aim=aim,LanePoint=lane,PreviewTarget=target,Curvature=0,TrafficPreview=adopted};
            };
        }
        public static void RetainedInactiveWheelCannotBecomeInvisible(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station)
        {
            Paused(owner);Need(owner.Car.Metrics.Model!=3,"real non-race rebuild retaining allocated inactive wheels required");
            var all=new Collider[16];var layout=owner.Car.GetComponent<ActualVehiclePhysicalLayout>();int count=layout.CopyObservationShapes(owner.Car.Body,owner.Car.Metrics.Model,all);Collider retained=null;
            for(int i=0;i<count;i++)if(!all[i].gameObject.activeInHierarchy&&all[i].name.StartsWith("Race wheel collision",StringComparison.Ordinal)){retained=all[i];break;}
            Need(retained,"fixture must originate from the real Apex-to-road-car factory rebuild, not fabricated inactive geometry");
            plan.PreviewTarget(station);Step(owner,driver,plan,station,plan.TrafficPreview,plan.TrafficRoute);Need(driver.LastCommand.Target>0,"actual baseline retained-wheel road car remains operational");
            bool activeSelf=retained.gameObject.activeSelf,wasEnabled=retained.enabled;
            try
            {retained.enabled=true;retained.gameObject.SetActive(true);Step(owner,driver,plan,station,plan.TrafficPreview,plan.TrafficRoute);Need(driver.LastCommand.Target==0&&driver.TrafficSafety.Reason.StartsWith("player physical traffic hull unavailable",StringComparison.Ordinal),"actual retained wheel GameObject activation in complete cached inventory must explicitly refuse");}
            finally{retained.gameObject.SetActive(activeSelf);retained.enabled=wasEnabled;}
        }
        public static void RepeatedUnqualifiedMeshRefuses(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station)
        {
            Paused(owner);var wheels=owner.Car.GetComponentInChildren<VehicleObstacleWheels>();Need(wheels,"genuine Hekla physical cylinder factory required");
            var mesh=wheels.transform.Find("Off-road tyre contact 1").GetComponent<MeshCollider>();var original=mesh.sharedMesh;
            var invalid=UnityEngine.Object.Instantiate(original);invalid.name="Unqualified fixture mesh";
            try
            {
                mesh.sharedMesh=invalid;plan.PreviewTarget(station);
                for(int i=0;i<4;i++)
                {Step(owner,driver,plan,station,plan.TrafficPreview,plan.TrafficRoute);Need(driver.LastCommand.Target==0&&driver.TrafficSafety.Reason.StartsWith("player physical traffic hull unavailable",StringComparison.Ordinal),"unqualified registered mesh refuses on EVERY repeated evaluation "+i);}
                mesh.sharedMesh=original;Step(owner,driver,plan,station,plan.TrafficPreview,plan.TrafficRoute);Need(driver.LastCommand.Target>0,"restoring actual qualified Hekla mesh restores normal support");
            }
            finally{mesh.sharedMesh=original;UnityEngine.Object.DestroyImmediate(invalid);}
        }
        public static void FreshPreviousProducerRejected(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan current,DeveloperRoadPlan previous,float station)
        {
            Paused(owner);Need(!ReferenceEquals(current,previous),"two genuine route producers required");current.PreviewTarget(station);previous.PreviewTarget(station);
            Step(owner,driver,current,station,previous.TrafficPreview,current.TrafficRoute);
            Need(driver.LastCommand.Target==0&&driver.TrafficSafety.Reason=="traffic lane expected route differs","fresh previous producer cannot select a divergent future route");
            Step(owner,driver,current,station,current.TrafficPreview,current.TrafficRoute);Need(driver.LastCommand.Target>0,"current genuine producer resumes normal clear-road request");
        }
        public static IEnumerator StaleWallSnapshotRejected(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station)
        {
            Paused(owner);plan.PreviewTarget(station);var stale=plan.TrafficPreview;
            yield return new WaitForSecondsRealtime(.16f);
            Step(owner,driver,plan,station,stale,plan.TrafficRoute);
            Need(driver.LastCommand.Target==0&&driver.TrafficSafety.Reason=="traffic lane preview stale","wall age rejects snapshot even with paused fixed clock");
        }
        // Input/selection regression only: temporary setup poses/velocity in a
        // paused disposable scene, no Physics.Simulate and no pass for real stops.
        public static IEnumerator AdverseActorBeyondEgoWindow(GameSession owner,StigRoadDriverV2 driver,DeveloperRoadPlan plan,float station,TrafficCar lead)
        {
            Paused(owner);Need(lead&&lead.Session==owner,"actual owned registered traffic required");
            var car=owner.Car;var leadBody=lead.GetComponent<Rigidbody>();var savedPosition=leadBody.position;var savedRotation=leadBody.rotation;var savedSpeed=lead.Speed;var savedVelocity=car.Body.linearVelocity;
            Need(leadBody.isKinematic,"controlled real kinematic traffic source fixture required");
            try
            {
                car.Body.linearVelocity=car.Body.rotation*Vector3.forward*26;
                yield return new WaitForSecondsRealtime(.11f);plan.PreviewTarget(station);
                var snapshot=plan.TrafficPreview;Need(snapshot!=null&&snapshot.Points.Length>=16,"actual admitted source preview must extend beyond ego stopping window");
                Step(owner,driver,plan,station,snapshot,plan.TrafficRoute);Need(driver.LastCommand.Target>0,"baseline actual observed corridor clear enough for a positive request");
                var safety=driver.TrafficSafety;double ego=StigTrafficStoppingMath.NeededDistance(26,safety.Deceleration,safety.ResponseSeconds)+18;
                int index=snapshot.Points.Length-2;float along=0;for(int i=0;i<index;i++)along+=new Vector2(snapshot.Points[i+1].x-snapshot.Points[i].x,snapshot.Points[i+1].z-snapshot.Points[i].z).magnitude;
                Need(along>ego,"selected actual observed actor lies beyond the former ego-only selection horizon");
                var forward=(snapshot.Points[index+1]-snapshot.Points[index]).normalized;leadBody.position=VehicleGeometry.RoadRestPosition(snapshot.Points[index],lead.Visual.Model);leadBody.rotation=Quaternion.LookRotation(-forward,Vector3.up);lead.Speed=35;
                Step(owner,driver,plan,station,snapshot,plan.TrafficRoute);
                Need(safety.Actor==lead.name+"#"+lead.GetEntityId()&&safety.AdverseTravelReserve>0&&driver.LastCommand.Target==0,"full admitted preview selects already-observed wrong-way actor and reserves its adverse travel");
            }
            finally{car.Body.linearVelocity=savedVelocity;leadBody.position=savedPosition;leadBody.rotation=savedRotation;lead.Speed=savedSpeed;}
        }
    }
}
