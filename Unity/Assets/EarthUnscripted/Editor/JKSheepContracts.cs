using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json.Linq;
using R=EarthUnscripted.SheepSceneryRules;
namespace EarthUnscripted.Editor
{
    public static class JKSheepContracts
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        public static void Run()
        {
            int checks=0;var cases=new JArray();var objects=new List<GameObject>();var meshes=new List<Mesh>();
            void Need(bool yes,string description){checks++;if(!yes)throw new Exception(description);cases.Add(description);}
            GameObject Root(string name){var root=new GameObject(name);objects.Add(root);return root;}
            string output=Arg("-earthCandidateReport");
            try
            {
                bool Threat(Vector3 car,Vector3 velocity,out Vector3 escape)=>R.Threat(Vector3.zero,car,velocity,Vector3.forward,2.3f,0,out escape,out _);
                Need(Threat(new Vector3(0,0,-20),Vector3.forward*15,out var escape),"Approaching player corridor causes avoidance before contact");
                Need(Mathf.Abs(escape.x)>.8f,"Head-on approach chooses lateral escape rather than running directly along the car path");
                Need(!Threat(new Vector3(0,0,-20),Vector3.back*15,out _),"Receding car does not trigger a new scare");
                Need(!Threat(new Vector3(0,0,-8),Vector3.zero,out _),"Stationary separated car does not cause perpetual fleeing");
                Need(Threat(new Vector3(0,0,-4),Vector3.forward*.5f,out _),"Slow directly closing car is not ignored by the former 2m/s cutoff");
                Need(!Threat(new Vector3(0,0,-20),Vector3.right*15,out _),"Distant crossing motion outside collision corridor is ignored");
                Need(!Threat(new Vector3(0,8,-5),Vector3.forward*15,out _),"Car on separated upper deck does not scare ground sheep");
                Need(Threat(Vector3.zero,Vector3.zero,out var overlap)&&overlap.sqrMagnitude>.9f,"Exact stationary overlap has a finite nonzero escape");
                Need(!Threat(new Vector3(float.NaN,0,0),Vector3.forward,out _),"Nonfinite vehicle coordinates are refused");
                // A genuine kinematic TrafficCar body is sampled through the
                // production observation path; this must not use its Speed field.
                var session=Root("JK isolated session").AddComponent<GameSession>();
                var scenery=Root("JK scenery").AddComponent<LivingScenery>();scenery.Session=session;
                var profile=new PlayerProfile{livingScenery=true,animalScenery=true,peopleScenery=false};
                typeof(GameSession).GetProperty("Profile").SetValue(session,profile);
                var playerRoot=Root("JK player");var body=playerRoot.AddComponent<Rigidbody>();body.useGravity=false;
                var player=playerRoot.AddComponent<VehicleController>();typeof(GameSession).GetProperty("Car").SetValue(session,player);
                // Kinematic observation uses the same policy regardless of role;
                // invoke private actual-root observer through registered roster.
                var populationType=typeof(GameSession).Assembly.GetType("EarthUnscripted.VehiclePopulation.SessionVehiclePopulation");
                var population=Activator.CreateInstance(populationType,Hidden,null,new object[]{session,false},null);
                typeof(GameSession).GetField("actualVehicles",Hidden).SetValue(session,population);
                var domain=populationType.GetProperty("Domain",Hidden).GetValue(population);
                var domainType=domain.GetType();var roleType=domainType.GetNestedType("Role",BindingFlags.NonPublic);
                // Register through the domain's own factory ticket (not an
                // invented threat list). Its actor layout is irrelevant to the
                // decorative observer; mark its completed member as ready below.
                var ambientRoot=Root("JK actual ambient");var ambient=ambientRoot.AddComponent<TrafficCar>();
                var ambientBody=ambientRoot.GetComponent<Rigidbody>();ambientBody.position=new Vector3(0,0,-12);ambient.Speed=0;
                var reserve=domainType.GetMethod("BeginFactory",Hidden);
                Need(reserve!=null,"Actual vehicle roster reservation API present");
                var parameters=reserve.GetParameters();
                // API signature is intentionally asserted rather than silently
                // replacing a failed actual integration with helper-only data.
                Need(parameters.Length==2,"Actual roster BeginFactory slot/role signature");
                var ticket=reserve.Invoke(domain,new object[]{"JK ambient",Enum.Parse(roleType,"Traffic")});
                ticket.GetType().GetMethod("Observe",Hidden).Invoke(ticket,new object[]{ambientRoot});
                var member=ticket.GetType().GetMethod("CommitObservedRoot",Hidden).Invoke(ticket,null);
                member.GetType().GetField("LayoutPending",Hidden).SetValue(member,false);
                var sample=typeof(LivingScenery).GetMethod("ObserveSheepVehicles",Hidden);
                sample.Invoke(scenery,null);
                var history=(IDictionary)typeof(LivingScenery).GetField("sheepVehicleHistory",Hidden).GetValue(scenery);
                Need(history.Contains(ambientBody),"Production observer includes actual registered ambient car, not just player");
                var previous=history[ambientBody];var vehicleType=previous.GetType();
                vehicleType.GetField("Position").SetValue(previous,new Vector3(0,0,-15));vehicleType.GetField("Time").SetValue(previous,Time.time-.2f);history[ambientBody]=previous;
                typeof(LivingScenery).GetField("nextCheck",Hidden).SetValue(scenery,0f);sample.Invoke(scenery,null);
                var observed=history[ambientBody];var observedVelocity=(Vector3)vehicleType.GetField("Velocity").GetValue(observed);
                Need(observedVelocity.z>14&&ambient.Speed==0,"Kinematic ambient movement is inferred from actual positions even when requested Speed is zero");
                Need(R.Threat(Vector3.zero,ambientBody.position,observedVelocity,Vector3.forward,2.3f,0,out _,out _),"Actual ambient observation feeds production threat policy");
                previous=history[ambientBody];vehicleType.GetField("Position").SetValue(previous,new Vector3(0,0,-500));vehicleType.GetField("Time").SetValue(previous,Time.time-.2f);history[ambientBody]=previous;
                typeof(LivingScenery).GetField("nextCheck",Hidden).SetValue(scenery,0f);sample.Invoke(scenery,null);
                Need(((Vector3)vehicleType.GetField("Velocity").GetValue(history[ambientBody]))==Vector3.zero,"Recycled/teleported traffic does not invent an enormous closing velocity");
                var fear=new R.Fear();Need(fear.Observe(true,Vector3.right,10),"Threat starts retained fright state");
                Need(fear.Observe(false,Vector3.zero,12.9f),"Momentary absent/receding threat does not chatter out of flight");
                Need(!fear.Observe(false,Vector3.zero,13.1f),"Fright state expires after its calm period");
                int probes=0;Need(!R.TryEscape(Vector3.zero,Vector3.right,0,p=>{probes++;return false;},out _),"Fully trapped sheep refuses movement");Need(probes==7,"Trap search is bounded to seven directions");
                Need(R.TryEscape(Vector3.zero,Vector3.forward,0,p=>p.x<-.05f,out var left)&&left.x<0,"Blocked forward/right escapes can choose the other side");
                Need(!R.TryEscape(Vector3.zero,Vector3.right,0,p=>p.magnitude>1,out _),"Unsupported intervening gap is not jumped to a supported endpoint");
                var facing=R.Face(Quaternion.identity,Vector3.back,.1f);var step=R.HeadingStep(facing,Vector3.back,3.2f,.1f);
                Need(step==Vector3.zero,"Sheep turns before attempting a reversal");
                facing=R.Face(Quaternion.identity,new Vector3(1,0,1),.1f);step=R.HeadingStep(facing,new Vector3(1,0,1),3.2f,.1f);
                Need(Vector3.Cross(facing*Vector3.forward,step).sqrMagnitude<.000001f,"Moving sheep translates along its actual heading without side-slip");
                bool Flat(Vector3 p,out float height){height=0;return true;}
                bool Unsupported(Vector3 p,out float height){height=0;return p.x<.2f;}
                Need(R.TryGroundedFootprint(Vector3.zero,0,false,Flat,p=>false,p=>false,out _),"Complete flat footprint is accepted");
                Need(!R.TryGroundedFootprint(Vector3.zero,0,false,Unsupported,p=>false,p=>false,out _),"Missing corner support rejects whole sheep footprint");
                Need(!R.TryGroundedFootprint(Vector3.zero,0,false,Flat,p=>p.z>.4f,p=>false,out _),"Mapped road/water under a footprint corner is rejected");
                Need(!R.TryGroundedFootprint(Vector3.zero,0,false,Flat,p=>false,p=>true,out _),"Body clearance blocker prevents movement");
                bool Deck(Vector3 p,out float height){height=5;return true;}
                Need(!R.TryGroundedFootprint(Vector3.zero,0,false,Deck,p=>false,p=>false,out _),"Candidate cannot snap onto a different height deck");
                // Real colliders: a roof and vehicle above owned terrain must not
                // be selected as ground, and hidden/mismatched ground is refused.
                var groundOwner=Root("JK owned ground");var world=groundOwner.AddComponent<WorldBuilder>();typeof(GameSession).GetProperty("World").SetValue(session,world);var terrain=Root("Terrain");terrain.transform.SetParent(groundOwner.transform,false);
                var mesh=new Mesh{vertices=new[]{new Vector3(-5,0,-5),new Vector3(-5,0,5),new Vector3(5,0,-5),new Vector3(5,0,5)},triangles=new[]{0,1,2,2,1,3}};mesh.RecalculateBounds();meshes.Add(mesh);
                terrain.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=terrain.AddComponent<MeshRenderer>();terrain.AddComponent<MeshCollider>().sharedMesh=mesh;
                var roof=Root("JK roof");roof.transform.SetParent(groundOwner.transform,false);roof.transform.position=Vector3.up*4;roof.AddComponent<BoxCollider>().size=new Vector3(5,.3f,5);
                var fakeGround=Root("Terrain");fakeGround.transform.position=Vector3.up*2;fakeGround.AddComponent<MeshFilter>().sharedMesh=mesh;fakeGround.AddComponent<MeshRenderer>();fakeGround.AddComponent<MeshCollider>().sharedMesh=mesh;
                Physics.SyncTransforms();var hits=new RaycastHit[32];
                Need(R.TryOwnedTerrainGround(groundOwner.transform,Vector3.zero,hits,out float y)&&Mathf.Abs(y)<.001f,"Actual ground query ignores roof, vehicle bodies and unrelated terrain owners");
                var blocked=typeof(LivingScenery).GetMethod("SheepBlocked",Hidden);
                Need(!(bool)blocked.Invoke(scenery,new object[]{Vector3.zero}),"Actual body clearance permits its own valid terrain support");
                var wall=Root("JK fence obstacle");wall.transform.position=new Vector3(0,.6f,0);wall.AddComponent<BoxCollider>().size=new Vector3(.1f,1,1);Physics.SyncTransforms();
                Need((bool)blocked.Invoke(scenery,new object[]{Vector3.zero}),"Actual obstacle collider blocks sheep body clearance");wall.SetActive(false);
                renderer.enabled=false;Need(!R.TryOwnedTerrainGround(groundOwner.transform,Vector3.zero,hits,out _),"Invisible owned terrain cannot support decorative sheep");renderer.enabled=true;
                var build=typeof(LivingScenery).GetMethod("Build",Hidden);var actor=build.Invoke(scenery,new object[]{12,1});var actorType=actor.GetType();var sheep=(Transform)actorType.GetField("Root").GetValue(actor);objects.Add(sheep.gameObject);
                Need(sheep.GetComponentsInChildren<Collider>(true).Length==0,"Procedural sheep is explicitly decorative without colliders");
                float minimum=float.PositiveInfinity;foreach(var r in sheep.GetComponentsInChildren<Renderer>())minimum=Mathf.Min(minimum,r.bounds.min.y);
                Need(Mathf.Abs(minimum)<.002f,"Resting hoof bases meet root ground plane without the old 2cm sinking");
                Need(sheep.GetComponentsInChildren<Renderer>(true).Length<=22,"New shape has no more renderers than old sheep");
                var animate=typeof(LivingScenery).GetMethod("AnimateSheep",Hidden);var head=(Transform)actorType.GetField("Head").GetValue(actor);
                animate.Invoke(scenery,new object[]{actor,0f,false,1f});float grazing=Quaternion.Angle(Quaternion.identity,head.localRotation);
                Need(grazing>55,"Actual idle sheep lowers its articulated head to graze");animate.Invoke(scenery,new object[]{actor,.15f,true,1f});
                Need(Quaternion.Angle(Quaternion.identity,head.localRotation)<1,"Actual frightened moving sheep raises its head");
                var actors=(IList)typeof(LivingScenery).GetField("actors",Hidden).GetValue(scenery);actors.Add(actor);
                profile.animalScenery=false;typeof(LivingScenery).GetMethod("Update",Hidden).Invoke(scenery,null);
                Need(!sheep.gameObject.activeSelf&&history.Count==0,"Actual animal toggle hides existing sheep and clears all sheep observation work");
                scenery.Initialize(session);Need(scenery.Count==1,"Disabled animal group does not generate replacement actors");
                var resident=build.Invoke(scenery,new object[]{0,0});var deer=build.Invoke(scenery,new object[]{20,2});actors.Add(resident);actors.Add(deer);
                var residentRoot=(Transform)resident.GetType().GetField("Root").GetValue(resident);var deerRoot=(Transform)deer.GetType().GetField("Root").GetValue(deer);objects.Add(residentRoot.gameObject);objects.Add(deerRoot.gameObject);
                profile.peopleScenery=true;typeof(LivingScenery).GetMethod("Update",Hidden).Invoke(scenery,null);
                Need(residentRoot.gameObject.activeSelf&&!deerRoot.gameObject.activeSelf&&!sheep.gameObject.activeSelf,"Actual animal disable preserves independently enabled resident roots");
                profile.livingScenery=false;profile.animalScenery=true;typeof(LivingScenery).GetMethod("Update",Hidden).Invoke(scenery,null);
                Need(!residentRoot.gameObject.activeSelf&&!deerRoot.gameObject.activeSelf&&!sheep.gameObject.activeSelf,"Master scenery disable overrides both enabled subgroups");scenery.Initialize(session);
                Need(scenery.Count==3,"Master disable performs no actor generation");
                File.WriteAllText(output,new JObject{{"status","passed"},{"checks",checks},{"cases",cases},{"scope","Production sheep policy, actual ambient roster/motion observation, procedural model and owned collider ground query. No native visual, biological calibration or performance acceptance claim."}}.ToString());EditorApplication.Exit(0);
            }
            catch(Exception e){File.WriteAllText(output,new JObject{{"status","failed"},{"checks",checks},{"cases",cases},{"error",e.ToString()}}.ToString());Debug.LogException(e);EditorApplication.Exit(1);}
            finally{foreach(var root in objects)if(root)UnityEngine.Object.DestroyImmediate(root);foreach(var mesh in meshes)if(mesh)UnityEngine.Object.DestroyImmediate(mesh);}
        }
        static string Arg(string key){var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:"";}
    }
}
