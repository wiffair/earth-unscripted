using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EarthUnscripted.NewbridgePrototype;
namespace EarthUnscripted.Editor
{
    // Reuses the bounded production-mesh world and strict physical tick checks.
    // The approach begins before the 2.4m handoff instead of already at the node.
    public static class TrafficJunctionEarlyApproachVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        const BindingFlags StaticHidden=BindingFlags.Static|BindingFlags.NonPublic;
        static readonly Type Fixture=typeof(TrafficJunctionTransitionVerification);
        static readonly Type World=Fixture.GetNestedType("World",BindingFlags.NonPublic);
        static int checks;
        static void Check(bool value,string reason){if(!value)throw new InvalidDataException("TRAFFIC EARLY APPROACH FAIL "+reason);checks++;}
        static object Get(TrafficCar car,string name)=>typeof(TrafficCar).GetField(name,Hidden).GetValue(car);
        static void Set(TrafficCar car,string name,object value)=>typeof(TrafficCar).GetField(name,Hidden).SetValue(car,value);
        static T Field<T>(object world,string name)=>(T)World.GetField(name).GetValue(world);
        static void Call(object world,string name,params object[] args)=>World.GetMethod(name).Invoke(world,args);
        static GeoRoad[] Pair(float turn)=>(GeoRoad[])Fixture.GetMethod("Pair",StaticHidden).Invoke(null,new object[]{turn,3.8f,6.8f});
        static object Create(int side,GeoRoad[] roads,float remaining)
        {
            var world=Activator.CreateInstance(World,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{side,roads[0],roads[1],true},null);
            var car=Field<TrafficCar>(world,"car");var body=Field<Rigidbody>(world,"body");var region=Field<GeoRegion>(world,"region");
            float progress=roads[0].length-remaining;Set(car,"networkDistance",progress);
            var position=region.RoadPoint(roads[0],progress,out var forward);
            float lane=Mathf.Min(Mathf.Max(0,roads[0].width*.5f-Core.VehicleDimensions.ForModel(0).BodyWidth*.5f-.20f),Mathf.Min(roads[0].width*.24f,2.4f));
            position+=Vector3.Cross(Vector3.up,forward).normalized*lane*side;
            position.y=region.RoadSurfaceHeightForRoad(roads[0],position.x,position.z);
            body.position=VehicleGeometry.RoadRestPosition(position,0);body.rotation=Quaternion.LookRotation(forward);Physics.SyncTransforms();return world;
        }
        static NewbridgeWorld.Control IncomingControl(string kind)
        {
            var c=new NewbridgeWorld.Control{id="incoming-"+kind,kind=kind,x=0,y=1000,z=0,dz=1};
            if(kind=="traffic_signals")
            {
                c.phaseDx=0;c.phaseDz=1;
                if(TrafficControlPhase.State(c,Time.time,"GB")==2){c.phaseDx=1;c.phaseDz=0;}
                Check(TrafficControlPhase.State(c,Time.time,"GB")!=2,"incoming signal is actually red");
            }
            return c;
        }
        static string CurveFailures(object world)
        {
            return CurveFailures(Field<TrafficCar>(world,"car"),Field<GeoRegion>(world,"region"));
        }
        public static string CurveFailures(TrafficCar car,GeoRegion region)
        {
            var body=car.GetComponent<Rigidbody>();
            var args=new object[]{Get(car,"junctionTransitionEnd"),null,null,null};typeof(TrafficCar).GetMethod("JunctionLanePose",Hidden).Invoke(car,args);
            Vector3 start=body.position,end=(Vector3)args[1],sf=body.rotation*Vector3.forward,ef=(Vector3)args[2],delta=end-start;
            float chord=delta.magnitude,h=Mathf.Min(4,chord*.4f),cross=sf.x*ef.z-sf.z*ef.x,sr=chord,er=chord;
            if(Mathf.Abs(cross)>.05f){float a=(delta.x*ef.z-delta.z*ef.x)/cross,b=(sf.x*delta.z-sf.z*delta.x)/cross;if(a>.1f&&b>.1f&&a<=12&&b<=12){sr=a;er=b;}}
            var handles=new[]{new Vector2(h,h),new Vector2(sr,er),new Vector2(sr*.8f,er*.8f),new Vector2(sr*.55f,er*.55f),new Vector2(sr,er*.55f),new Vector2(sr+Core.VehicleDimensions.ForModel(0).BodyLength*.43f,er*.24f)};
            var box=car.GetComponent<BoxCollider>();var inverse=Quaternion.Inverse(car.transform.rotation);
            var centre=inverse*(box.transform.TransformPoint(new Vector3(box.center.x,0,box.center.z))-car.transform.position);
            var hx=inverse*box.transform.TransformVector(Vector3.right*box.size.x*.5f);var hz=inverse*box.transform.TransformVector(Vector3.forward*box.size.z*.5f);string result="";
            for(int candidate=0;candidate<handles.Length;candidate++)
            {
                var a=start+sf*Mathf.Min(12,handles[candidate].x);var b=end-ef*Mathf.Min(12,handles[candidate].y);
                int count=Mathf.CeilToInt((Vector3.Distance(start,a)+Vector3.Distance(a,b)+Vector3.Distance(b,end))/.2f)+1;
                result+="\nCANDIDATE "+candidate+" handles="+handles[candidate]+" count="+count;
                if(count>129){result+=" polygon rejected";continue;}
                for(int i=0;i<count;i++)
                {
                    float t=(float)i/(count-1),u=1-t;var point=u*u*u*start+3*u*u*t*a+3*u*t*t*b+t*t*t*end;
                    var tangent=3*u*u*(a-start)+6*u*t*(b-a)+3*t*t*(end-b);if(tangent.sqrMagnitude<.000001f){result+=" zero tangent";break;}var rotation=Quaternion.LookRotation(tangent,Vector3.up);
                    if((bool)typeof(TrafficCar).GetMethod("JunctionPoseSupported",Hidden).Invoke(car,new object[]{point,rotation}))continue;
                    result+=" firstRejected="+i+" pose="+point.ToString("F5")+" yaw="+rotation.eulerAngles.y;
                    if(!(bool)typeof(TrafficCar).GetMethod("JunctionBodyClear",Hidden).Invoke(car,new object[]{point,rotation})){result+=" bodyBlocked";break;}
                    bool found=false;
                    for(int row=0;row<5&&!found;row++)for(int col=0;col<3;col++)
                    {
                        var probe=point+rotation*(centre+hx*((col-1)*.96f)+hz*((row-2)*.48f));
                        if((bool)typeof(TrafficCar).GetMethod("JunctionSupportPoint",Hidden).Invoke(car,new object[]{probe}))continue;
                        var projection=region.ProjectRoadForVehicle(probe,probe.y-VehicleGeometry.RoadRestPosition(Vector3.zero,0).y);
                        result+=" probe="+row+"/"+col+" "+probe.ToString("F5")+" owner="+projection.Road?.id+" onRoad="+projection.OnRoad;
                        foreach(var hit in Physics.RaycastAll(new Vector3(probe.x,projection.SurfaceHeight+.55f,probe.z),Vector3.down,.8f,~0,QueryTriggerInteraction.Ignore))if(hit.rigidbody!=body)result+=" hit="+hit.collider.name+" y="+hit.point.y;
                        found=true;break;
                    }
                    if(!found)result+=" raisedPavingVeto";break;
                }
            }
            return result;
        }
        static void Turns()
        {
            foreach(int side in new[]{-1,1})foreach(float turn in new[]{0f,90f,-90f})
            {
                var roads=Pair(turn);using(var world=(IDisposable)Create(side,roads,5))
                {
                    Call(world,"Drive",600);
                    Check(Field<bool>(world,"transferred")&&Field<bool>(world,"active")&&Field<bool>(world,"completed"),"physical approach completes side="+side+" turn="+turn+Fixture.GetMethod("JoinFailure",StaticHidden).Invoke(null,new object[]{world})+CurveFailures(world));
                    Check((float)Get(Field<TrafficCar>(world,"car"),"networkDistance")>7,"normal target driving resumes");
                }
            }
        }
        static void IncomingStops()
        {
            foreach(string kind in new[]{"traffic_signals","stop"})
            {
                var roads=Pair(0);roads[0].NativeControls=new[]{IncomingControl(kind)};
                using(var world=(IDisposable)Create(1,roads,3.5f))
                {
                    var car=Field<TrafficCar>(world,"car");car.Speed=0;
                    Call(world,"Drive",20);
                    Check(!Field<bool>(world,"transferred")&&ReferenceEquals(car.RoadForDiagnostics,roads[0]),"uncommitted "+kind+" retains incoming owner");
                    Check(Mathf.Abs((float)Get(car,"networkDistance")-(roads[0].length-3.5f))<.001f,"uncommitted "+kind+" does not creep");
                }
                roads=Pair(0);roads[0].NativeControls=new[]{IncomingControl(kind)};
                using(var world=(IDisposable)Create(1,roads,2.4f))
                {
                    Call(world,"Tick");
                    Check(Field<bool>(world,"transferred"),"already committed "+kind+" follows existing threshold");
                }
            }
        }
        static void SourceLimit()
        {
            var roads=Pair(0);roads[0].limit=10;roads[1].limit=60;
            using(var world=(IDisposable)Create(1,roads,2.4f))
            {
                var car=Field<TrafficCar>(world,"car");car.Speed=0;Call(world,"Tick");
                Check(Field<bool>(world,"transferred"),"limit test selected connector");
                Call(world,"Drive",150);
                Check(Get(car,"junctionTransitionRoad")!=null&&car.Speed<=10/2.23694f*.75f+.001f,"incoming posted limit caps the unfinished connector");
            }
        }
        [MenuItem("Earth Unscripted/Verify Traffic Junction Early Approach")]
        public static void Run()
        {
            if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Run outside Play Mode");
            checks=0;var mode=Physics.simulationMode;float dt=Time.fixedDeltaTime,scale=Time.timeScale;bool suppressed=GameSession.SuppressAutomaticLaunch;
            try
            {
                GameSession.SuppressAutomaticLaunch=true;Physics.simulationMode=SimulationMode.Script;Time.fixedDeltaTime=.01f;Time.timeScale=1;
                Turns();IncomingStops();SourceLimit();
                // Preserve the original target-control and publication assertions.
                Fixture.GetMethod("RedTarget",StaticHidden).Invoke(null,null);
                Fixture.GetMethod("PublicationAndReset",StaticHidden).Invoke(null,null);
                Debug.Log("TRAFFIC EARLY APPROACH PASS checks="+checks+" using original strict production-world ticks");
            }
            finally{Physics.simulationMode=mode;Time.fixedDeltaTime=dt;Time.timeScale=scale;GameSession.SuppressAutomaticLaunch=suppressed;}
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    }
}
