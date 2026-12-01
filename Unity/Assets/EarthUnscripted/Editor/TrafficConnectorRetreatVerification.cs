using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    // Stage-only fixture. Reuses the existing supported collidable World rather
    // than adding an alternative support model; run with the unchanged suite.
    public static class TrafficConnectorRetreatVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static object Get(TrafficCar car,string name)=>typeof(TrafficCar).GetField(name,Hidden).GetValue(car);
        static object Call(TrafficCar car,string name,params object[] args)=>typeof(TrafficCar).GetMethod(name,Hidden).Invoke(car,args);
        static void Check(bool okay,string why){if(!okay)throw new InvalidDataException("CONNECTOR RETREAT FAIL "+why);}
        static Vector3 P(float z)=>new Vector3(0,1000,z);
        static GeoRoad Road(string id,string start,string end,float a,float b)=>new GeoRoad{id=id,start=start,end=end,kind="residential",width=6,NativeTravelWidth=6,limit=30,points=new[]{P(a),P(b)}};
        static void Simulate(){Physics.Simulate(.01f);Physics.SyncTransforms();}
        static void Separated(TrafficCar car,TrafficCar peer)
        {
            Check(car.GetComponent<Rigidbody>().isKinematic,"donor stays kinematic");
            if(!peer.gameObject.activeInHierarchy)return;
            foreach(var a in car.GetComponentsInChildren<BoxCollider>())foreach(var b in peer.GetComponentsInChildren<BoxCollider>())
                Check(!Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,b,b.transform.position,b.transform.rotation,out _,out float depth)||depth<=.01f,"physical bodies never overlap");
        }
        static void Case(int side,bool partial,bool replacePublication)
        {
            var source=Road("retreat-source","south","join",-200,0);
            var target=Road("retreat-target","join","north",0,200);
            var worldType=typeof(TrafficCooperationVerification).GetNestedType("World",BindingFlags.NonPublic);
            var world=Activator.CreateInstance(worldType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{side,new[]{source,target}},null);
            try
            {
                var region=(GeoRegion)worldType.GetField("region").GetValue(world);
                var car=(TrafficCar)worldType.GetMethod("Car").Invoke(world,new object[]{source,197.65f,1,0f});
                var peer=(TrafficCar)worldType.GetMethod("Car").Invoke(world,new object[]{target,90f,-1,0f});
                Vector3 sourceAnchor=car.PhysicsPosition;
                Check((bool)Call(car,"SelectJunctionTransition",region),"degree-two legal handoff");
                Check(ReferenceEquals(Get(car,"networkRoad"),target)&&Vector3.Distance(sourceAnchor,car.PhysicsPosition)<.00001f,"handoff preserves physical source pose");
                if(partial)
                {
                    Check((bool)Call(car,"PlanJunctionTransition"),"supported connector plan");
                    for(int i=0;i<200;i++){Call(car,"TickJunctionTransition",.018f,.01f);Simulate();}
                    Check((float)Get(car,"junctionTransitionArc")>3,"consumed partial connector arc");
                }
                var anchor=car.PhysicsPosition;var facing=car.GetComponent<Rigidbody>().rotation;
                object[] zero={0f,true,Vector3.zero,Quaternion.identity,null};
                Check((bool)Call(car,"RetreatPose",zero)&&Vector3.Distance((Vector3)zero[2],anchor)<.00001f,"zero reverse distance is exact actual pose");
                Check((bool)Call(car,"ClearRetreat",6f,true),"real supported six-metre retreat");
                Call(car,"StartTrafficAgreement",peer,6f,false,Vector3.zero);
                Check((bool)Get(car,"cooperationDonor"),"connector remains eligible to donate");
                float maxStep=0;
                for(int i=0;i<1500&&(int)Get(car,"cooperationPhase")!=2;i++)
                {
                    var before=car.PhysicsPosition;
                    Call(car,"SynchronizeJunctionTransition",region);Call(car,"TickTrafficAgreement",.01f);Simulate();
                    maxStep=Mathf.Max(maxStep,Vector3.Distance(before,car.PhysicsPosition));Separated(car,peer);
                }
                Check((int)Get(car,"cooperationPhase")==2&&car.CooperativeReverseMetres>3&&car.CooperativeReverseMetres<=35,"genuine bounded retreat reaches hold");
                Check(maxStep<.08f,"all reverse steps continuous");
                if(replacePublication)
                {
                    region.roads=(GeoRoad[])region.roads.Clone();
                    var held=car.PhysicsPosition;Call(car,"SynchronizeJunctionTransition",region);
                    Check(!(bool)Get(car,"junctionPublicationBlocked")&&Vector3.Distance(held,car.PhysicsPosition)<.00001f,"equivalent publication rebinds without a physical jump");
                }
                peer.gameObject.SetActive(false); // Cleanup must invite continuous retracing.
                for(int i=0;i<1500&&(int)Get(car,"cooperationPhase")!=0;i++)
                {
                    var before=car.PhysicsPosition;
                    Call(car,"SynchronizeJunctionTransition",region);Call(car,"TickTrafficAgreement",.01f);Simulate();
                    Check(Vector3.Distance(before,car.PhysicsPosition)<.08f,"every retrace step continuous");Separated(car,peer);
                }
                Check((int)Get(car,"cooperationPhase")==0&&Vector3.Distance(anchor,car.PhysicsPosition)<.0001f&&Quaternion.Angle(facing,car.GetComponent<Rigidbody>().rotation)<.01f,"peer disappearance returns exact physical anchor");
                var resumed=car.PhysicsPosition;
                Call(car,"TickJunctionTransition",.018f,.01f);Simulate();
                Check(Vector3.Distance(resumed,car.PhysicsPosition)<.08f,"resumed target connector has no forward jump");
            }
            finally{((IDisposable)world).Dispose();}
        }
        public static void Run()
        {
            var mode=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                foreach(int side in new[]{-1,1})foreach(bool partial in new[]{false,true})
                {Case(side,partial,false);Case(side,partial,true);}
                Debug.Log("TRAFFIC CONNECTOR RETREAT PASS pre-node/partial-arc, both sides, peer disappearance and stale-publication rejection");
            }
            finally{Physics.simulationMode=mode;}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
