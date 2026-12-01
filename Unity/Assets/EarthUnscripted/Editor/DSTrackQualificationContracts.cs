// PREPARED SOURCE ONLY. Coordinator must compile and execute in an inactive
// actual Unity Editor. Deliberately constructed poses/flags exercise geometry
// and producer API contracts; they are NOT native vehicle-motion evidence.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using EarthUnscripted.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    public static class DSTrackQualificationContracts
    {
        const string Source="/private/tmp/earth33-DS-track-qualification/fixtures/spielberg.json";
        const string SourceSha="99563c850c9c814f3ced8df19633cf4152ff358f95cadec7fbae3fc106459496";
        static readonly Vector3 Before=new Vector3(-500.3144226074219f,43.69305419921875f,373.6146545410156f);
        static readonly Vector3 After=new Vector3(-500.3339538574219f,43.704410552978516f,373.858154296875f);
        const float Dt=.01f;
        static int checks;
        static readonly JArray Cases=new JArray();
        static void Need(bool value,string message)
        {
            checks++;if(value)return;
            var error=new InvalidOperationException("DS track qualification: "+message);
            error.Data["DSTrackQualificationWitness"]=new JObject{["status"]="failed",["checks"]=checks,["cases"]=Cases.DeepClone(),["nativeAccepted"]=false}.ToString();
            throw error;
        }
        static string Sha(byte[] data){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
        static string Option(string name,string fallback)
        {var args=Environment.GetCommandLineArgs();for(int i=0;i+1<args.Length;i++)if(args[i]==name)return args[i+1];return fallback;}
        static void Set(VehicleController car,string property,object value)
        {typeof(VehicleController).GetProperty(property,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(car,value);}
        static GeoRegion Region(byte[] bytes)
        {var region=JsonUtility.FromJson<GeoRegion>(Encoding.UTF8.GetString(bytes));Need(region!=null&&region.circuit,"real circuit document");region.Prepare();return region;}
        static void Pose(VehicleController car,Vector3 position,Quaternion rotation,Vector3 velocity,bool grounded)
        {
            // Inactive disposable geometry fixture ONLY: no Update/FixedUpdate,
            // force application or Physics.Simulate occurs in these contracts.
            car.transform.SetPositionAndRotation(position,rotation);car.Body.position=position;car.Body.rotation=rotation;
            car.Body.linearVelocity=velocity;car.Body.angularVelocity=Vector3.zero;Set(car,"Grounded",grounded);Set(car,"Steering",0f);
            for(int i=0;i<4;i++){car.WheelGrounded[i]=grounded;car.ContactPoints[i]=position;car.ContactNormals[i]=Vector3.up;}
            Cases.Add(new JObject{["kind"]="fixture-pose-readback",["requested"]=new JArray(position.x,position.y,position.z),["observedBody"]=new JArray(car.Body.position.x,car.Body.position.y,car.Body.position.z),["observedTransform"]=new JArray(car.transform.position.x,car.transform.position.y,car.transform.position.z),["actorEnabled"]=car.gameObject.activeInHierarchy,["controllerEnabled"]=car.enabled,["applicationPlaying"]=Application.isPlaying});
            Need((car.Body.position-position).sqrMagnitude<1e-8f,"fixture pose readback");
            Need((car.Body.linearVelocity-velocity).sqrMagnitude<1e-8f,"fixture velocity readback");
        }
        sealed class PairResult
        {
            public LapProjectionContinuity Proof;
            public JObject Diagnostic;
            public CircuitTrackLimits.Observation BeforeLimits,AfterLimits;
            public float From,To;
        }
        static PairResult Pair(string name,RoutePath route,VehicleController car,Vector3 a,Vector3 b,
            bool grounded=true,bool pit=false,float mappedOffset=0,Vector3? velocity=null,Quaternion? afterRotation=null,float dt=Dt)
        {
            var state=new CircuitProjectionContinuity.State();var v=velocity??(b-a)/Dt;
            Pose(car,a,Quaternion.identity,v,grounded);float from=route.Closest(a,out _,out _);
            var prime=state.Observe(route,car,from,from+mappedOffset,pit,dt,out var firstDiagnostic);
            Need(!prime.Qualified&&firstDiagnostic==null,name+" first observation cannot invent a proof");
            var first=state.CurrentLimits;
            Pose(car,b,afterRotation??Quaternion.identity,v,grounded);float to=route.Closest(b,out _,out _);
            var proof=state.Observe(route,car,to,to+mappedOffset,pit,dt,out var diagnostic);
            var second=state.CurrentLimits;
            Cases.Add(new JObject{["name"]=name,["qualified"]=proof.Qualified,["from"]=from,["to"]=to,["bodyMovedMetres"]=Vector3.Distance(a,b),["firstLimits"]=CircuitTrackLimits.Json(first),["secondLimits"]=CircuitTrackLimits.Json(second),["diagnostic"]=diagnostic});
            return new PairResult{Proof=proof,Diagnostic=diagnostic,BeforeLimits=first,AfterLimits=second,From=from+mappedOffset,To=to+mappedOffset};
        }
        static string Reason(PairResult result)=>result.Diagnostic?["reason"]?.ToString();
        static string GeometryReason(PairResult result)=>result.Diagnostic?["geometry"]?["reason"]?.ToString();
        static LapTracker Armed(float length,float station)
        {
            var tracker=new LapTracker(length);tracker.Reset(length-.1f);
            Need(tracker.Tick(Dt,.1f,true,100,true)==LapEvent.Started,"real native tracker start");
            float previous=.1f;
            while(previous+1<station){previous+=1;Need(tracker.Tick(Dt,previous,true,100,true)!=LapEvent.Aborted,"normal native progression to fixture station");}
            Need(tracker.Tick(Dt,station,true,100,true)!=LapEvent.Aborted,"native fixture previous endpoint");return tracker;
        }
        public static JObject Run()
        {
            checks=0;Cases.Clear();
            Need(!Application.isPlaying,"inactive Editor required");
            Need(UnityEngine.Object.FindObjectsByType<GameSession>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length==0,"no active or inactive live GameSession");
            Need(!CircuitReplacementArt.Enabled,"exact mapped paint prerequisite; do not silently disable replacement art");
            string path=Option("-earthUnscriptedTrackQualificationSource",Source);byte[] bytes=File.ReadAllBytes(path);
            Need(Sha(bytes)==SourceSha,"exact retained GP source SHA");var region=Region(bytes);var route=new RoutePath(region);
            Need(route.Points.Length==1082&&region.id=="download-circuit-proof-spielberg","retained GP identity/count");
            DHTrackLimitContracts.Run();int dtoChecks=DSCompletedLapContracts.Run();
            var root=new GameObject("DS INACTIVE geometry-only Brook fixture");root.SetActive(false);
            try
            {
                var body=root.AddComponent<Rigidbody>();var car=root.AddComponent<VehicleController>();
                typeof(VehicleController).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(car,null);
                var visual=root.AddComponent<CarVisual>();visual.Build(Color.cyan,true,0);car.Visual=visual;
                // Actual Rigidbody pose API needs an enabled actor; Editor remains nonplaying.
                // Disable all script callbacks before activation; no simulation/update is run.
                car.enabled=false;visual.enabled=false;root.SetActive(true);
                car.ApplyTuning(GarageRules.CreateDefault().Active);
                Need(car.Body==body&&car.Metrics.Model==0&&car.PhysicalModelActive,"actual physical Brook API");
                Need(Mathf.Abs(car.Metrics.TyreWidthAt(0)-.225f)<1e-6f&&Mathf.Abs(car.Metrics.Wheelbase-2.72f)<1e-6f,"declared Brook geometry");
                var positive=Pair("exact-GP-constructed-legal-yaw0",route,car,Before,After);
                Need(positive.BeforeLimits.Known&&positive.AfterLimits.Known&&!positive.BeforeLimits.AllFourOutside&&!positive.AfterLimits.AllFourOutside,"actual tyre classifier sees legal constructed endpoints");
                Need(positive.To-positive.From>5&&Vector3.Distance(Before,After)<.25f,"source-nearest jump exercises original native rejection");
                Need(positive.Proof.Qualified,"strict actual Unity geometry positive — preserve failed witness if refused");
                var plain=Armed(route.Length,positive.From);var qualified=Armed(route.Length,positive.From);
                float speed=(After-Before).magnitude/Dt;
                Need(plain.Tick(Dt,positive.To,true,speed,true)==LapEvent.Aborted,"unqualified tracker still rejects discontinuity");
                Need(qualified.Tick(Dt,positive.To,true,speed,true,positive.Proof)!=LapEvent.Aborted&&qualified.Valid&&qualified.Armed,"qualified actual geometric token reaches native tracker");
                Need(!Pair("velocity-inconsistent-with-observed-motion",route,car,Before,After,velocity:Vector3.zero).Proof.Qualified,"inconsistent endpoint velocity rejected");
                var rotation=Pair("rotation-inconsistent-with-zero-angular-velocity",route,car,Before,After,afterRotation:Quaternion.Euler(0,20,0));
                Need(!rotation.Proof.Qualified&&Reason(rotation)=="actual_body_motion_discontinuity","actual pose rotation continuity enforced");
                var reverse=Pair("reverse-source-branch",route,car,After,Before);
                Need(!reverse.Proof.Qualified&&GeometryReason(reverse)=="reverse_or_seam_transition","reverse branch cannot qualify");
                var pit=Pair("pit-mapping-active",route,car,Before,After,pit:true);
                Need(!pit.Proof.Qualified&&Reason(pit)=="pit_mapping_or_main_station_mismatch","pit mapping rejected");
                var mapped=Pair("mapped-source-mismatch",route,car,Before,After,mappedOffset:.25f);
                Need(!mapped.Proof.Qualified&&Reason(mapped)=="pit_mapping_or_main_station_mismatch","coordinate-system mismatch rejected");
                var air=Pair("unsupported-endpoints-geometrically-legal",route,car,Before,After,grounded:false);
                Need(air.BeforeLimits.Known&&!air.BeforeLimits.AllFourOutside&&!air.Proof.Qualified&&Reason(air)=="unsupported_endpoint","airborne does not imply four-out but cannot qualify this support-bound proof");
                var outside=Pair("exact-GP-constructed-four-out-yaw0",route,car,new Vector3(-497.9447021484375f,43.6943359375f,373.7561340332031f),new Vector3(-497.9568786621094f,43.70793151855469f,374.056640625f));
                Need(outside.BeforeLimits.AllFourOutside&&outside.AfterLimits.AllFourOutside&&!outside.Proof.Qualified,"actual four-out never qualifies a geometric bypass");
                var badClock=Pair("invalid-clock-step",route,car,Before,After,dt:.2f);
                Need(!badClock.Proof.Qualified&&Reason(badClock)=="invalid_clock_step","invalid clock proof refused");
                // Derived negative geometry, explicitly not the original source:
                // a redundant vertex leaves the same polyline and local paint shape,
                // but turns a 216->217 nearest switch into 216->218. The bounded
                // candidate deliberately does not waive this multi-segment case.
                var splitRegion=Region(bytes);var old=splitRegion.route;var points=new List<Vector3>(old);
                points.Insert(218,Vector3.Lerp(old[217],old[218],.5f));splitRegion.route=points.ToArray();var splitRoute=new RoutePath(splitRegion);
                var multi=Pair("derived-GP-redundant-vertex-nonadjacent",splitRoute,car,Before,After);
                Need(multi.BeforeLimits.Known&&multi.AfterLimits.Known&&!multi.BeforeLimits.AllFourOutside&&!multi.AfterLimits.AllFourOutside,"multi-segment negative retains geometric tyre legality");
                Need(!multi.Proof.Qualified&&GeometryReason(multi)=="not_forward_adjacent","multi-segment branch remains conservatively unqualified");
                // Derived nonlocal tie: duplicate only remote source segments,
                // keeping the original selected local corner untouched.
                var tiedRegion=Region(bytes);tiedRegion.route[900]=tiedRegion.route[216];tiedRegion.route[901]=tiedRegion.route[217];tiedRegion.route[902]=tiedRegion.route[218];
                var tied=Pair("derived-GP-nonlocal-tied-branch",new RoutePath(tiedRegion),car,Before,After);
                Need(!tied.Proof.Qualified,"nonlocal tied branch refused even if some tyre touches either route corridor");
                bool previous= CircuitReplacementArt.Enabled;
                try
                {
                    CircuitReplacementArt.Enabled=true;
                    var unknown=Pair("replacement-boundary-unknown",new RoutePath(Region(bytes)),car,Before,After);
                    Need(!unknown.BeforeLimits.Known&&!unknown.AfterLimits.Known&&!unknown.BeforeLimits.AllFourOutside&&!unknown.AfterLimits.AllFourOutside&&!unknown.Proof.Qualified,"unknown never invents four-out or qualification");
                }
                finally{CircuitReplacementArt.Enabled=previous;}
                DOPriorPlanningContracts.Run(route);
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            return new JObject{["status"]="passed",["checks"]=checks,["dtoChecks"]=dtoChecks,["sourcePath"]=path,["sourceSha256"]=SourceSha,["cases"]=Cases.DeepClone(),["scope"]="Inactive actual Unity geometry/API and real Core tracker contracts. Deliberately assigned fixture poses, velocities and Grounded flags; no Physics.Simulate, actual car driving, lap or native physics acceptance.",["nativeAccepted"]=false};
        }
    }
}
