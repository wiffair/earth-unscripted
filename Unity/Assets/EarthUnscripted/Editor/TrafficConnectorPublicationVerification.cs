using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Stage-only: real collidable World/support guards, no alternative geometry
    // model. This fixture must be compiled/run by the integration owner.
    public static class TrafficConnectorPublicationVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static object Get(TrafficCar car,string name)=>typeof(TrafficCar).GetField(name,Hidden).GetValue(car);
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static object Call(TrafficCar car,string name,params object[] args)=>typeof(TrafficCar).GetMethod(name,Hidden).Invoke(car,args);
        static void Check(bool okay,string why){if(!okay)throw new InvalidDataException("CONNECTOR PUBLICATION FAIL "+why);}
        static Vector3 P(float z)=>new Vector3(0,1000,z);
        static GeoRoad Road(string id,string start,string end,float a,float b)=>new GeoRoad{id=id,NativeSourceWay=id+"-way",start=start,end=end,kind="residential",width=6,NativeTravelWidth=6,limit=30,points=new[]{P(a),P(b)}};
        static GeoRoad Clone(GeoRoad road)
        {
            var copy=(GeoRoad)typeof(object).GetMethod("MemberwiseClone",Hidden).Invoke(road,null);
            copy.points=(Vector3[])road.points.Clone();return copy;
        }
        static void Publish(GeoRegion region,params GeoRoad[] roads)
        {region.roads=roads;region.RebuildRenderQueryIndexesOnly(true);Physics.SyncTransforms();}
        static void Retry(TrafficCar car,GeoRegion region)
        {
            // Physics.Simulate does not advance realtimeSinceStartup. Backdate
            // only the retry clock to emulate the next real second in script QA.
            Set(car,"junctionPublicationRetryAt",0f);Call(car,"SynchronizeJunctionTransition",region);
        }
        static void Step(TrafficCar car,TrafficCar peer,GeoRegion region)
        {
            var before=car.PhysicsPosition;
            Call(car,"SynchronizeJunctionTransition",region);Call(car,"TickTrafficAgreement",.01f);
            Physics.Simulate(.01f);Physics.SyncTransforms();
            Check(Vector3.Distance(before,car.PhysicsPosition)<.08f,"every donation/retrace step < .08m");
            Check(car.GetComponent<Rigidbody>().isKinematic,"donor stays collidable/kinematic");
            if(!peer.gameObject.activeInHierarchy)return;
            foreach(var a in car.GetComponentsInChildren<BoxCollider>())foreach(var b in peer.GetComponentsInChildren<BoxCollider>())
                Check(!Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,b,b.transform.position,b.transform.rotation,out _,out float depth)||depth<=.01f,"physical bodies never overlap");
        }
        static void Case(int side,bool partial,int timing,string invalid,int irrelevantRoads=0)
        {
            var source=Road("publication-source","south","join",-200,0);
            var target=Road("publication-target","join","north",0,200);
            var worldType=typeof(TrafficCooperationVerification).GetNestedType("World",BindingFlags.NonPublic);
            var world=Activator.CreateInstance(worldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{side,new[]{source,target}},null);
            try
            {
                var region=(GeoRegion)worldType.GetField("region").GetValue(world);
                var car=(TrafficCar)worldType.GetMethod("Car").Invoke(world,new object[]{source,197.65f,1,0f});
                var peer=(TrafficCar)worldType.GetMethod("Car").Invoke(world,new object[]{target,90f,-1,0f});
                Check((bool)Call(car,"SelectJunctionTransition",region),"legal source handoff");
                if(partial)
                {
                    Check((bool)Call(car,"PlanJunctionTransition"),"real supported connector");
                    for(int i=0;i<200;i++){Call(car,"TickJunctionTransition",.018f,.01f);Physics.Simulate(.01f);Physics.SyncTransforms();}
                    Check((float)Get(car,"junctionTransitionArc")>3,"partial consumed arc");
                }
                var anchor=car.PhysicsPosition;var facing=car.GetComponent<Rigidbody>().rotation;
                var samples=(Vector3[])((Vector3[])Get(car,"junctionTransitionPoints")).Clone();
                int count=(int)Get(car,"junctionTransitionCount");float arc=(float)Get(car,"junctionTransitionArc");
                Check((bool)Call(car,"ClearRetreat",6f,true),"supported six-metre donor path");
                Call(car,"StartTrafficAgreement",peer,6f,false,Vector3.zero);
                Check((bool)Get(car,"cooperationDonor"),"physical connector donation starts");
                // timing 0: before first reverse; 1: held; 2: partly retraced.
                if(timing>0)
                {
                    for(int i=0;i<1500&&(int)Get(car,"cooperationPhase")!=2;i++)Step(car,peer,region);
                    Check((int)Get(car,"cooperationPhase")==2,"donation reaches hold");
                }
                if(timing==2)
                {
                    peer.gameObject.SetActive(false);
                    for(int i=0;i<60;i++)Step(car,peer,region);
                    Check((int)Get(car,"cooperationPhase")==3&&(float)Get(car,"retreatOffset")>0,"publication during actual retrace");
                }
                var nextSource=Clone(source);var nextTarget=Clone(target);
                Collider removedSupport=null;
                switch(invalid)
                {
                    case "deck":nextSource.layer=1;nextTarget.layer=1;break;
                    case "bridge":nextSource.bridge=true;break;
                    case "tunnel":nextTarget.tunnel=true;break;
                    case "source":nextSource.NativeSourceWay="unrelated-way";break;
                    case "target-source":nextTarget.NativeSourceWay="unrelated-way";break;
                    case "controls":nextTarget.NativeControls=new[]{new NewbridgeWorld.Control{id="new-red",kind="traffic_signals"}};break;
                    case "source-controls":nextSource.NativeControls=new[]{new NewbridgeWorld.Control{id="new-stop",kind="stop"}};break;
                    case "direction":nextTarget.oneWay=-1;break;
                    case "topology":nextSource.start="unknown-fork";break;
                    case "geometry":for(int i=0;i<nextSource.points.Length;i++)nextSource.points[i]+=Vector3.right*.4f;break;
                    case "unsupported":
                        // Production batches can contain several roads at a
                        // zero transform. Select actual source support by ray,
                        // not the old box-fixture object's centre position.
                        var sourceAnchor=(Vector3)Get(car,"junctionPhysicalAnchor");
                        foreach(var hit in Physics.RaycastAll(sourceAnchor+Vector3.up*.55f,Vector3.down,.8f,~0,QueryTriggerInteraction.Ignore))
                            if(hit.collider.name=="Road asphalt"&&!hit.rigidbody){removedSupport=hit.collider;removedSupport.enabled=false;break;}
                        Check(removedSupport!=null,"removed actual source support");Physics.SyncTransforms();break;
                }
                var publication=new List<GeoRoad>{nextSource,nextTarget};
                for(int i=0;i<irrelevantRoads;i++)
                {
                    var irrelevant=Road("unrelated-"+i,"unrelated-start-"+i,"unrelated-end-"+i,0,2);
                    irrelevant.points=new[]{new Vector3(1000+i*4,1000,0),new Vector3(1000+i*4,1000,2)};
                    publication.Add(irrelevant);
                }
                if(invalid=="duplicate-owner")publication.Add(Clone(nextTarget));
                Publish(region,publication.ToArray());
                if(irrelevantRoads>4096)Check(region.roads.Length>4096,"real published road array exceeds former owner ceiling");
                var stopped=car.PhysicsPosition;Retry(car,region);
                Check(Vector3.Distance(stopped,car.PhysicsPosition)<.00001f,"publication itself never moves body");
                if(invalid!=null)
                {
                    Check((bool)Get(car,"junctionPublicationBlocked"),"unsafe publication holds: "+invalid);
                    float deadline=(float)Get(car,"junctionPublicationRetryAt");
                    // Deterministically hold the existing throttle window while
                    // script physics executes; repeated sync cannot renew it.
                    Set(car,"junctionPublicationRetryAt",Time.realtimeSinceStartup+100f);
                    float heldDeadline=(float)Get(car,"junctionPublicationRetryAt");
                    peer.gameObject.SetActive(false);
                    for(int i=0;i<20;i++)Step(car,peer,region);
                    Check(Vector3.Distance(stopped,car.PhysicsPosition)<.00001f&&
                        (float)Get(car,"junctionPublicationRetryAt")==heldDeadline,"invalid remains held without per-tick heavy attempts");
                    Check(deadline>0,"failed attempt schedules finite retry");
                    if(removedSupport)removedSupport.enabled=true;
                    Publish(region,Clone(source),Clone(target));Retry(car,region);
                }
                Check(!(bool)Get(car,"junctionPublicationBlocked")&&(bool)Call(car,"PhysicalConnectorCursorValid"),"current equivalent owners automatically recover");
                Check(Array.IndexOf(region.roads,(GeoRoad)Get(car,"networkRoad"))>=0,"legal owner is current publication");
                float projected=region.RoadProgress((GeoRoad)Get(car,"networkRoad"),car.PhysicsPosition);
                Check(Mathf.Abs((float)Get(car,"networkDistance")-(car.Direction>0?projected:((GeoRoad)Get(car,"networkRoad")).length-projected))<.001f,"true current body projection rebound");
                Check((int)Get(car,"junctionTransitionCount")==count&&(float)Get(car,"junctionTransitionArc")==arc,"consumed curve cursor unchanged");
                var retained=(Vector3[])Get(car,"junctionTransitionPoints");
                for(int i=0;i<count;i++)Check(retained[i]==samples[i],"entire original curve retained");
                peer.gameObject.SetActive(false);
                for(int i=0;i<1500&&(int)Get(car,"cooperationPhase")!=0;i++)Step(car,peer,region);
                Check((int)Get(car,"cooperationPhase")==0&&Vector3.Distance(anchor,car.PhysicsPosition)<.0001f&&Quaternion.Angle(facing,car.GetComponent<Rigidbody>().rotation)<.01f,"peer disappears: exact physical anchor retraced");
                Check(car.CooperativeReverseMetres<=35,"real reverse travel bound retained");
                var resumed=car.PhysicsPosition;Call(car,"TickJunctionTransition",.018f,.01f);Physics.Simulate(.01f);Physics.SyncTransforms();
                Check(Vector3.Distance(resumed,car.PhysicsPosition)<.08f,"original connector resumes continuously");
            }
            finally{((IDisposable)world).Dispose();}
        }
        static void KnownSourceAtFork()
        {
            var source=Road("short-source","south","join",-4,0);var target=Road("fork-target","join","north",0,200);
            var worldType=typeof(TrafficCooperationVerification).GetNestedType("World",BindingFlags.NonPublic);
            var world=Activator.CreateInstance(worldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{-1,new[]{source,target}},null);
            try
            {
                var region=(GeoRegion)worldType.GetField("region").GetValue(world);
                var car=(TrafficCar)worldType.GetMethod("Car").Invoke(world,new object[]{source,1.65f,1,0f});
                Check((bool)Call(car,"SelectJunctionTransition",region),"known source handoff before fork-publication check");
                var branch=Road("third-arm","join","east",0,20);branch.points=new[]{P(0),new Vector3(20,1000,0)};
                region.roads=new[]{source,target,branch};region.RebuildRenderQueryIndexesOnly(true);
                Call(car,"RememberTrafficRoad",source,1,target); // actual degree-three history clear
                Call(car,"CapturePhysicalConnectorCursor",source,1); // explicit actual source, never guessed
                Check(!(bool)Get(car,"junctionPhysicalInvalid")&&(int)Get(car,"junctionPhysicalHistory")==-1,"known actual source remains valid with no earlier-fork history");
                object[] near={1f,true,Vector3.zero,Quaternion.identity,null};
                object[] beyond={2f,true,Vector3.zero,Quaternion.identity,null};
                Check((bool)Call(car,"JunctionSourceRetreatPose",near)&&!(bool)Call(car,"JunctionSourceRetreatPose",beyond),"source-only reverse allowed; unknown earlier branch refused");
            }
            finally{((IDisposable)world).Dispose();}
        }
        static void OwnerCandidateIndex()
        {
            var source=Road("index-source","south","join",-200,0);var target=Road("index-target","join","north",0,200);
            var worldType=typeof(TrafficCooperationVerification).GetNestedType("World",BindingFlags.NonPublic);
            var world=Activator.CreateInstance(worldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{-1,new[]{source,target}},null);
            try
            {
                var region=(GeoRegion)worldType.GetField("region").GetValue(world);
                var car=(TrafficCar)worldType.GetMethod("Car").Invoke(world,new object[]{source,100f,1,0f});
                var reversed=Clone(target);reversed.start=target.end;reversed.end=target.start;Array.Reverse(reversed.points);
                Publish(region,source,reversed);
                object[] reverseArgs={region,target,P(20),null,0};
                Check((bool)Call(car,"JunctionFindOwner",reverseArgs)&&ReferenceEquals(reverseArgs[3],reversed)&&(int)reverseArgs[4]==-1,"start-node adjacency includes geometrically reversed owner");
                var loop=Road("index-loop","loop","loop",0,200);
                loop.points=new[]{P(0),new Vector3(20,1000,100),P(200),new Vector3(-20,1000,100),P(0)};
                Publish(region,source,loop); // retained shape has its real closed-loop arc length
                var loopOwner=Clone(loop);
                Publish(region,source,loopOwner,loopOwner);
                Check(region.RoadsAtJunction("loop").Count==4,"self-loop and repeated publication reference produce all four adjacency entries");
                object[] sameArgs={region,loop,P(20),null,0};
                Check((bool)Call(car,"JunctionFindOwner",sameArgs)&&ReferenceEquals(sameArgs[3],loopOwner),"repeated same owner reference is unambiguous");
                Publish(region,source,loopOwner,loopOwner,Clone(loopOwner));
                object[] duplicateArgs={region,loop,P(20),null,0};
                Check(!(bool)Call(car,"JunctionFindOwner",duplicateArgs),"distinct equivalent self-loop owner is ambiguous after repeated same reference");
            }
            finally{((IDisposable)world).Dispose();}
        }
        public static void Run()
        {
            var mode=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                KnownSourceAtFork();
                OwnerCandidateIndex();
                Case(-1,true,1,null,4097);
                foreach(int side in new[]{-1,1})foreach(bool partial in new[]{false,true})for(int timing=0;timing<3;timing++)Case(side,partial,timing,null);
                foreach(string invalid in new[]{"deck","bridge","tunnel","source","target-source","controls","source-controls","direction","topology","geometry","unsupported","duplicate-owner"})Case(-1,true,1,invalid);
                Debug.Log("TRAFFIC CONNECTOR PUBLICATION PASS clone owners pre-node/partial arc, reverse/held/retrace, invalid holds, recovery, continuous peer-disappearance retrace, >4096 publication, indexed reversed/self-loop owners");
            }
            finally{Physics.simulationMode=mode;}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
