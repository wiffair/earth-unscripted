using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted
{
    public sealed class LivingScenery : MonoBehaviour
    {
        sealed class Actor {public Transform Root;public Transform[] Limbs;public int Kind,Seed;public Vector3 Home,Target;public float Phase,Wait,Retry,NextSheepTick,NextEscapePlan;public Transform Head;public GameObject Detail;public SheepSceneryRules.Fear Fear;}
        public GameSession Session;readonly List<Actor> actors=new List<Actor>();float nextCheck;
        readonly List<SheepVehicle> sheepVehicles=new List<SheepVehicle>(32);
        readonly Dictionary<Rigidbody,SheepVehicle> sheepVehicleHistory=new Dictionary<Rigidbody,SheepVehicle>();
        readonly HashSet<Rigidbody> observedBodies=new HashSet<Rigidbody>();
        readonly List<Rigidbody> retiredBodies=new List<Rigidbody>();
        readonly RaycastHit[] sheepGroundHits=new RaycastHit[32];
        readonly Collider[] sheepOverlap=new Collider[24];
        struct SheepVehicle {public Rigidbody Body;public Vector3 Position,Velocity,Forward;public float Time,Radius;}
        // Decorative animals: intentionally no Rigidbody or collision body. They
        // avoid real vehicle/obstacle volumes but never apply forces to a car.

        public int Count=>actors.Count;
        public void Initialize(GameSession session)
        {
            Session=session;EnsureRequestedActors();
        }
        bool KindEnabled(int kind)=>Session&&Session.Profile!=null&&SheepSceneryRules.KindEnabled(Session.Profile.livingScenery,Session.Profile.peopleScenery,Session.Profile.animalScenery,kind);
        void EnsureRequestedActors()
        {
            for(int i=0;i<24;i++){int kind=i<12?0:i<20?1:2;if(!KindEnabled(kind)||actors.Exists(a=>a.Seed==i))continue;var actor=Build(i,kind);actors.Add(actor);Place(actor);}
        }
        Actor Build(int seed,int kind)
        {
            var root=new GameObject(kind==0?"Walking resident":kind==1?"Grazing sheep":"Woodland deer").transform;root.SetParent(transform,false);var a=new Actor{Root=root,Kind=kind,Seed=seed,Phase=seed};var limbs=new List<Transform>();
            var dark=Geometry.Material("Wildlife dark",new Color(.055f,.045f,.035f));var wool=Geometry.Material("Sheep wool",new Color(.78f,.76f,.66f),0,.08f);var fur=Geometry.Material("Deer fur",new Color(.32f,.18f,.085f),0,.1f);
            if(kind==0)
            {
                var clothes=Geometry.Material("Resident jacket "+(seed%4),new[]{new Color(.16f,.23f,.29f),new Color(.28f,.13f,.09f),new Color(.25f,.3f,.17f),new Color(.3f,.26f,.3f)}[seed%4]);var trousers=Geometry.Material("Resident trousers",new Color(.08f,.1f,.13f));var skin=Geometry.Material("Resident skin "+(seed%3),new[]{new Color(.62f,.41f,.28f),new Color(.36f,.23f,.16f),new Color(.78f,.57f,.43f)}[seed%3]);
                Geometry.Primitive(PrimitiveType.Capsule,"Jacket",root,new Vector3(0,1.13f,0),new Vector3(.41f,.33f,.25f),clothes);Geometry.Primitive(PrimitiveType.Capsule,"Neck",root,new Vector3(0,1.50f,0),new Vector3(.13f,.085f,.13f),skin);Geometry.Primitive(PrimitiveType.Sphere,"Head",root,new Vector3(0,1.65f,.01f),new Vector3(.24f,.3f,.24f),skin);Geometry.Primitive(PrimitiveType.Sphere,"Hair",root,new Vector3(0,1.73f,-.025f),new Vector3(.25f,.17f,.24f),dark);Geometry.Primitive(PrimitiveType.Sphere,"Nose",root,new Vector3(0,1.65f,.135f),new Vector3(.05f,.06f,.05f),skin);
                foreach(int side in new[]{-1,1})
                {
                    var leg=new GameObject("Walking leg").transform;leg.SetParent(root,false);leg.localPosition=new Vector3(side*.11f,.83f,0);Geometry.Primitive(PrimitiveType.Capsule,"Trouser leg",leg,new Vector3(0,-.34f,0),new Vector3(.15f,.34f,.17f),trousers);Geometry.Box("Shoe",leg,new Vector3(0,-.75f,.06f),new Vector3(.17f,.12f,.29f),dark);limbs.Add(leg);
                    var arm=new GameObject("Walking arm").transform;arm.SetParent(root,false);arm.localPosition=new Vector3(side*.25f,1.4f,0);Geometry.Primitive(PrimitiveType.Capsule,"Sleeve",arm,new Vector3(0,-.25f,0),new Vector3(.13f,.25f,.13f),clothes);Geometry.Primitive(PrimitiveType.Sphere,"Hand",arm,new Vector3(0,-.52f,0),Vector3.one*.11f,skin);limbs.Add(arm);
                }
            }
            else if(kind==1) BuildSheep(a,root,limbs,wool,dark);
            else
            {
                bool deer=kind==2;float h=deer?.92f:.68f;var coat=deer?fur:wool;
                Geometry.Primitive(PrimitiveType.Capsule,"Body",root,new Vector3(0,h,0),new Vector3(deer?.43f:.54f,deer?.62f:.55f,deer?.48f:.6f),coat).transform.localRotation=Quaternion.Euler(90,0,0);
                if(!deer)for(int i=0;i<10;i++){float angle=i*2.4f;Geometry.Primitive(PrimitiveType.Sphere,"Wool fleece",root,new Vector3(Mathf.Sin(angle)*.2f,h+Mathf.Cos(angle)*.16f,(i/9f-.5f)*.8f),new Vector3(.32f,.32f,.32f),coat);}
                Geometry.Primitive(PrimitiveType.Capsule,"Neck",root,new Vector3(0,h+.22f,.43f),new Vector3(.2f,.34f,.23f),deer?fur:dark).transform.localRotation=Quaternion.Euler(22,0,0);Geometry.Primitive(PrimitiveType.Sphere,"Head",root,new Vector3(0,h+.48f,.57f),new Vector3(.2f,.24f,.4f),deer?fur:dark);
                foreach(int side in new[]{-1,1}){Geometry.Primitive(PrimitiveType.Sphere,"Ear",root,new Vector3(side*.15f,h+.6f,.5f),new Vector3(.16f,.07f,.09f),coat);Geometry.Primitive(PrimitiveType.Sphere,"Eye",root,new Vector3(side*.105f,h+.5f,.63f),Vector3.one*.025f,dark);}
                for(int i=0;i<4;i++){var leg=new GameObject("Walking animal leg").transform;leg.SetParent(root,false);leg.localPosition=new Vector3(i<2?-.17f:.17f,h-.12f,i%2==0?-.37f:.36f);float length=h-.1f;Geometry.Primitive(PrimitiveType.Capsule,"Leg",leg,new Vector3(0,-length*.5f,0),new Vector3(.08f,length*.5f,.09f),deer?fur:dark);limbs.Add(leg);}
                Geometry.Primitive(PrimitiveType.Capsule,"Tail",root,new Vector3(0,h+.1f,-.58f),new Vector3(.08f,.16f,.08f),coat).transform.localRotation=Quaternion.Euler(45,0,0);
            }
            a.Limbs=limbs.ToArray();return a;
        }
        void BuildSheep(Actor a,Transform root,List<Transform> limbs,Material wool,Material dark)
        {
            // A low, long fleece body and compact articulated head replace the
            // tall stacked capsules. Shared materials; four fleece lobes, not ten.
            Geometry.Primitive(PrimitiveType.Sphere,"Sheep fleece body",root,new Vector3(0,.66f,0),new Vector3(.63f,.65f,1.08f),wool);
            a.Detail=new GameObject("Sheep near detail");a.Detail.transform.SetParent(root,false);
            for(int i=0;i<4;i++)Geometry.Primitive(PrimitiveType.Sphere,"Fleece lobe",a.Detail.transform,new Vector3((i%2==0?-.14f:.14f),.77f,(i<2?-.24f:.24f)),new Vector3(.42f,.44f,.5f),wool);
            a.Head=new GameObject("Grazing head pivot").transform;a.Head.SetParent(root,false);a.Head.localPosition=new Vector3(0,.78f,.4f);
            Geometry.Primitive(PrimitiveType.Sphere,"Sheep neck",a.Head,new Vector3(0,.04f,.09f),new Vector3(.27f,.32f,.3f),wool);
            Geometry.Primitive(PrimitiveType.Sphere,"Sheep head",a.Head,new Vector3(0,.15f,.29f),new Vector3(.22f,.28f,.36f),dark);
            var muzzle=Geometry.Material("Sheep muzzle",new Color(.17f,.15f,.14f),0,.15f);
            Geometry.Primitive(PrimitiveType.Sphere,"Muzzle",a.Head,new Vector3(0,.09f,.43f),new Vector3(.18f,.14f,.13f),muzzle);
            var eye=Geometry.Material("Sheep eye glint",new Color(.38f,.32f,.2f),0,.55f);
            foreach(int side in new[]{-1,1}){
                Geometry.Primitive(PrimitiveType.Sphere,"Sheep ear",a.Head,new Vector3(side*.16f,.24f,.2f),new Vector3(.2f,.065f,.1f),dark).transform.localRotation=Quaternion.Euler(0,0,side*12);
                Geometry.Primitive(PrimitiveType.Sphere,"Sheep eye",a.Head,new Vector3(side*.103f,.19f,.35f),Vector3.one*.034f,eye);
            }
            for(int i=0;i<4;i++){
                var leg=new GameObject("Sheep leg pivot").transform;leg.SetParent(root,false);leg.localPosition=new Vector3(i<2?-.21f:.21f,.49f,i%2==0?-.34f:.34f);
                Geometry.Primitive(PrimitiveType.Capsule,"Sheep leg",leg,new Vector3(0,-.22f,0),new Vector3(.075f,.22f,.08f),dark);
                Geometry.Box("Sheep hoof",leg,new Vector3(0,-.465f,.012f),new Vector3(.085f,.05f,.105f),dark);limbs.Add(leg);
            }
            Geometry.Primitive(PrimitiveType.Sphere,"Sheep short tail",root,new Vector3(0,.65f,-.57f),new Vector3(.13f,.24f,.15f),wool);
        }
        void ObserveSheepVehicles()
        {
            if(Time.time<nextCheck)return;nextCheck=Time.time+.2f;
            sheepVehicles.Clear();observedBodies.Clear();
            void Observe(GameObject root){
                if(!root||!root.activeInHierarchy||!root.TryGetComponent<Rigidbody>(out var body)||observedBodies.Contains(body))return;
                observedBodies.Add(body);var position=body.position;var velocity=body.linearVelocity;
                if(sheepVehicleHistory.TryGetValue(body,out var previous)){
                    float elapsed=Time.time-previous.Time;
                    if(elapsed>.01f&&elapsed<1){var measured=(position-previous.Position)/elapsed;velocity=measured.magnitude<=120?measured:Vector3.zero;}
                }
                var visual=root.GetComponent<CarVisual>();var metric=Core.VehicleDimensions.ForModel(visual?visual.Model:0);
                var observation=new SheepVehicle{Body=body,Position=position,Velocity=velocity,Forward=body.rotation*Vector3.forward,Time=Time.time,Radius=Mathf.Sqrt(metric.ColliderWidth*metric.ColliderWidth+metric.ColliderLength*metric.ColliderLength)*.5f};
                sheepVehicleHistory[body]=observation;sheepVehicles.Add(observation);
            }
            // Same actual factory roster used by the session's traffic observers.
            // No inferred traffic speed or synthetic safety/population snapshot.
            Observe(Session.Car.gameObject);
            if(Session.ActualVehicles!=null){int count=0;foreach(var member in Session.ActualVehicles.Domain.OrderedMembers){if(++count>128)break;if(member.Retiring||member.LayoutPending||member.PosePending)continue;if(member.Root is GameObject root)Observe(root);}}
            retiredBodies.Clear();foreach(var pair in sheepVehicleHistory)if(!observedBodies.Contains(pair.Key))retiredBodies.Add(pair.Key);foreach(var body in retiredBodies)sheepVehicleHistory.Remove(body);
        }
        bool SheepGround(Vector3 point,out float height)
        {
            height=0;
            if(Session.World.AutomaticWorld)return Session.World.AutomaticWorld.Renderer.TryPublishedSceneryGround(point.x,point.z,out height);
            // Legacy/circuit worlds: only the owned, rendered terrain mesh is
            // ground authority. Roofs, road decks and vehicles cannot win a ray.
            return SheepSceneryRules.TryOwnedTerrainGround(Session.World.transform,point,sheepGroundHits,out height);
        }
        bool SheepBlocked(Vector3 point)
        {
            int count=Physics.OverlapCapsuleNonAlloc(point+Vector3.up*.36f,point+Vector3.up*.8f,.32f,sheepOverlap,~0,QueryTriggerInteraction.Ignore);
            if(count==sheepOverlap.Length)return true;
            for(int i=0;i<count;i++)if(!SheepSceneryRules.IsOwnedTerrain(sheepOverlap[i],Session.World.transform))return true;
            return false;
        }
        bool SheepPoint(Vector3 point,float previousHeight,bool initial,out Vector3 grounded)
        {
            return SheepSceneryRules.TryGroundedFootprint(point,previousHeight,initial,SheepGround,p=>{
                var region=Session.World.Route.Region;
                return region!=null&&(region.IsWater(p.x,p.z)||region.IsOnRoad(p,.75f));
            },SheepBlocked,out grounded);
        }
        void AnimateSheep(Actor a,float travel,bool frightened,float dt)
        {
            a.Phase+=travel*(frightened?10:8);
            for(int i=0;i<a.Limbs.Length;i++)a.Limbs[i].localRotation=Quaternion.Euler(travel>.0001f?Mathf.Sin(a.Phase+(i==0||i==3?0:Mathf.PI))*(frightened?28:16):0,0,0);
            float angle=frightened||travel>.0001f?0:63+Mathf.Sin(Time.time*1.7f+a.Seed)*5;
            a.Head.localRotation=Quaternion.RotateTowards(a.Head.localRotation,Quaternion.Euler(angle,0,0),dt*90);
        }
        void UpdateSheep(Actor a,float dt)
        {
            float gap=(a.Root.position-Session.Car.Body.position).sqrMagnitude;
            bool near=gap<90*90;if(a.Detail.activeSelf!=near)a.Detail.SetActive(near);
            // Distant sheep remain static scenery; no hidden multi-step catchup.
            // Nearby actors are eight at most and use bounded nonalloc queries.
            if(!near&&Time.time<a.NextSheepTick)return;
            a.NextSheepTick=Time.time+(near?0:.25f);dt=Mathf.Min(dt,near?.1f:.25f);
            bool threat=false;Vector3 escape=Vector3.zero;float highest=0;
            foreach(var vehicle in sheepVehicles){
                // Stale observations are withheld, never extrapolated through a
                // recycled/teleported car or treated as a stationary safe scene.
                if(Time.time-vehicle.Time>.3f)continue;
                if(SheepSceneryRules.Threat(a.Root.position,vehicle.Position,vehicle.Velocity,vehicle.Forward,vehicle.Radius,a.Seed,out var direction,out float urgency)&&urgency>highest){threat=true;escape=direction;highest=urgency;}
            }
            bool frightened=a.Fear.Observe(threat,escape,Time.time);
            if(Time.time<a.Fear.RetryAt){AnimateSheep(a,0,frightened,dt);return;}
            if(frightened&&(Time.time>=a.NextEscapePlan||(a.Target-a.Root.position).sqrMagnitude<.2f)){
                a.NextEscapePlan=Time.time+.35f;
                if(!SheepSceneryRules.TryEscape(a.Root.position,a.Fear.Direction,a.Seed,p=>SheepPoint(p,a.Root.position.y,false,out _),out var target)){
                    a.Fear.RetryAt=Time.time+.6f;AnimateSheep(a,0,true,dt);return;
                }
                a.Target=target;
            }else if(!frightened&&(a.Target-a.Root.position).sqrMagnitude<.15f){
                a.Wait-=dt;if(a.Wait>0){AnimateSheep(a,0,false,dt);return;}
                float angle=Time.time*.21f+a.Seed*2.4f;
                a.Target=a.Home+new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle))*6;a.Wait=2+a.Seed%3;
            }
            var delta=a.Target-a.Root.position;delta.y=0;
            var rotation=SheepSceneryRules.Face(a.Root.rotation,delta,dt);
            var step=SheepSceneryRules.HeadingStep(rotation,delta,frightened?3.2f:.5f,dt);
            a.Root.rotation=rotation;
            if(step.sqrMagnitude<.000001f){AnimateSheep(a,0,frightened,dt);return;}
            var candidate=a.Root.position+step;
            if(!SheepPoint(candidate,a.Root.position.y,false,out var supported)||Physics.SphereCast(a.Root.position+Vector3.up*.65f,.29f,step.normalized,out _,step.magnitude,~0,QueryTriggerInteraction.Ignore)){
                a.Fear.RetryAt=Time.time+.6f;a.Target=a.Root.position;a.Wait=1;AnimateSheep(a,0,frightened,dt);return;
            }
            float travel=step.magnitude;a.Root.position=supported;AnimateSheep(a,travel,frightened,dt);
        }
        float Ground(Vector3 point)
        {
            if(Physics.Raycast(point+Vector3.up*40,Vector3.down,out var hit,100,~(1<<8),QueryTriggerInteraction.Ignore))return hit.point.y;
            return Session.World.GeographicWorld?Session.World.GeographicWorld.MeshSurfaceHeight(point.x,point.z):Session.World.Route.TerrainHeight(point.x,point.z);
        }
        bool Clear(Vector3 point)
        {
            var region=Session.World.Route.Region;if(region==null)return true;if(region.IsWater(point.x,point.z))return false;
            foreach(var b in region.buildings)if(GeoRegion.Contains(b.points,new Vector2(point.x,point.z)))return false;return true;
        }
        void Place(Actor a)
        {
            var route=Session.World.Route;float progress=route.Closest(Session.Car.Body.position,out _,out _);var random=new System.Random(a.Seed*631+Mathf.RoundToInt(progress/200));Vector3 point=Vector3.zero;bool found=false;
            for(int attempt=0;attempt<18;attempt++)
            {
                float d=progress-140+(float)random.NextDouble()*340;float side=random.Next(2)==0?-1:1;
                float offset=route.Width(d)*.5f+(a.Kind==0?(Session.World.IsCircuit?18:2.4f):25+(float)random.NextDouble()*70);
                point=route.At(d,side*offset);
                if(Session.World.AutomaticWorld)
                {
                    // Route.At wraps around the original guided route. Sample the
                    // actual nearby road network instead as the player explores.
                    float angle=(float)random.NextDouble()*Mathf.PI*2;
                    var query=Session.Car.Body.position+new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle))*(75+(float)random.NextDouble()*140);
                    var nearby=route.Region.Nearest(query,out var centre,out float separation);
                    if(nearby==null||nearby.tunnel||nearby.bridge||separation>60)continue;
                    route.Region.RoadPoint(nearby,route.Region.RoadProgress(nearby,centre),out var forward);
                    offset=nearby.width*.5f+(a.Kind==0?2.4f:15+(float)random.NextDouble()*45);
                    point=centre+Vector3.Cross(Vector3.up,forward).normalized*side*offset;
                    if(!Session.World.AutomaticWorld.Renderer.HasGeometryAt(point))continue;
                }
                if(Vector3.Distance(point,Session.Car.Body.position)<45||Session.PopulationVisible(point,a.Kind==0?2:1.6f))continue;
                var region=route.Region;if(region!=null){if(region.IsOnRoad(point,1.5f))continue;}
                if(region!=null&&a.Kind==1&&region.Land(point.x,point.z)==3)continue;if(region!=null&&a.Kind==2&&region.Land(point.x,point.z)!=2)continue;
                if(a.Kind==1){if(SheepPoint(point,point.y,true,out var supported)&&Clear(supported)){point=supported;found=true;break;}}
                else if(Clear(point)){found=true;break;}
            }
            if(!found){a.Retry=Time.time+8;a.Root.gameObject.SetActive(false);return;}if(a.Kind!=1)point.y=Ground(point);a.Fear=default;a.NextSheepTick=a.NextEscapePlan=0;a.Root.position=point;a.Home=point;a.Target=point;a.Wait=(float)random.NextDouble()*3;a.Root.gameObject.SetActive(KindEnabled(a.Kind));
        }
        bool travelDirectionBlocked(Vector3 point,Vector3 direction)=>direction.sqrMagnitude>.01f&&Physics.SphereCast(point+Vector3.up*.85f,.23f,direction.normalized,out _,1.3f,~0,QueryTriggerInteraction.Ignore);
        void Update()
        {
            using var timing=WorkTelemetry.Measure("frame.scenery",null,8);
            if(!Session)return;
            foreach(var actor in actors)if(!KindEnabled(actor.Kind)&&actor.Root.gameObject.activeSelf)actor.Root.gameObject.SetActive(false);
            if(Session.Menu){nextCheck=0;sheepVehicles.Clear();sheepVehicleHistory.Clear();return;}EnsureRequestedActors();float dt=Time.deltaTime;
            if(KindEnabled(1))ObserveSheepVehicles();else{sheepVehicles.Clear();sheepVehicleHistory.Clear();nextCheck=0;}
            foreach(var a in actors)
            {
                if(!KindEnabled(a.Kind))continue;
                if(!a.Root.gameObject.activeSelf&&Time.time<a.Retry)continue;
                if(!a.Root.gameObject.activeSelf||((a.Root.position-Session.Car.Body.position).sqrMagnitude>330*330&&!Session.PopulationVisible(a.Root.position))){Place(a);continue;}
                if(Session.World.GeographicWorld&&!Session.World.GeographicWorld.HasSurface(a.Root.position))continue;
                if(a.Kind==1){UpdateSheep(a,dt);continue;}
                var away=a.Root.position-Session.Car.Body.position;away.y=0;bool flee=away.magnitude<18&&Session.Car.AbsoluteSpeed>2;
                if(flee)a.Target=a.Root.position+away.normalized*5;
                else if((a.Target-a.Root.position).sqrMagnitude<.1f)
                {
                    a.Wait-=dt;if(a.Wait>0)continue;float angle=Time.time*.31f+a.Seed*2.4f;a.Target=a.Home+new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle))*(a.Kind==0?8:12);a.Wait=a.Kind==0?.3f:2;
                }
                var target=a.Target;target.y=a.Root.position.y;var delta=target-a.Root.position;var candidate=a.Root.position+delta.normalized*Mathf.Min(delta.magnitude,dt*(flee?3.7f:a.Kind==0?1.15f:.6f));
                var region=Session.World.Route.Region;if(region!=null){if(region.IsWater(candidate.x,candidate.z)||region.IsOnRoad(candidate,1.1f)){a.Target=a.Home;a.Wait=1;continue;}}
                if(travelDirectionBlocked(a.Root.position,delta))
                {a.Target=a.Root.position+Quaternion.AngleAxis(90,Vector3.up)*delta.normalized*4;a.Wait=.5f;continue;}
                if(delta.sqrMagnitude>.01f)a.Root.rotation=Quaternion.RotateTowards(a.Root.rotation,Quaternion.LookRotation(delta),dt*140);float travel=Vector3.Distance(candidate,a.Root.position);candidate.y=Ground(candidate);a.Root.position=candidate;a.Phase+=travel*(a.Kind==0?5:7);
                for(int i=0;i<a.Limbs.Length;i++)a.Limbs[i].localRotation=Quaternion.Euler(Mathf.Sin(a.Phase+(i==0||i==3?0:Mathf.PI))*24,0,0);
            }
        }
    }
    // These policies are shared with Editor contracts. Thresholds are gameplay
    // assumptions, not a calibrated biological model or measured performance.
    public static class SheepSceneryRules
    {
        public delegate bool GroundSample(Vector3 point,out float height);
        public static bool KindEnabled(bool master,bool people,bool animals,int kind)=>master&&(kind==0?people:animals);
        static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        static bool Finite(Vector3 value)=>Finite(value.x)&&Finite(value.y)&&Finite(value.z);
        public struct Fear
        {
            public float Until,RetryAt;public Vector3 Direction;
            public bool Observe(bool danger,Vector3 escape,float now){if(danger){Until=now+3;Direction=escape;}return Direction.sqrMagnitude>.1f&&now<Until;}
        }
        public static bool Threat(Vector3 sheep,Vector3 vehicle,Vector3 velocity,Vector3 forward,float radius,int seed,out Vector3 escape,out float urgency)
        {
            escape=Vector3.zero;urgency=0;
            if(!Finite(sheep)||!Finite(vehicle)||!Finite(velocity)||!Finite(forward)||!Finite(radius)||radius<=0||Mathf.Abs(sheep.y-vehicle.y)>2.2f)return false;
            var away=sheep-vehicle;away.y=0;velocity.y=0;forward.y=0;
            float distance=away.magnitude,speed=velocity.magnitude;
            if(distance>45)return false;
            bool overlap=distance<radius+.65f;
            float closing=distance>.001f?Vector3.Dot(away/distance,velocity):speed;
            float approach=speed>.01f?Mathf.Clamp(Vector3.Dot(away,velocity)/(speed*speed),0,2):0;
            float closest=(away-velocity*approach).magnitude;
            if(!overlap&&(speed<.15f||closing<.15f||distance>Mathf.Max(8,speed*1.6f)+radius||closest>radius+3))return false;
            var heading=speed>.15f?velocity.normalized:forward.normalized;if(heading.sqrMagnitude<.5f)heading=Vector3.forward;
            var side=Vector3.Cross(Vector3.up,heading);float sign=Vector3.Dot(away,side);if(Mathf.Abs(sign)<.05f)sign=seed%2==0?1:-1;
            escape=(side*Mathf.Sign(sign)+(distance>.01f?away/distance:Vector3.zero)*.35f).normalized;
            urgency=(overlap?100:0)+Mathf.Max(0,closing)+1/(distance+1);return true;
        }
        public static bool TryEscape(Vector3 origin,Vector3 away,int seed,System.Func<Vector3,bool> safe,out Vector3 target)
        {
            target=origin;if(!Finite(away)||away.sqrMagnitude<.01f)return false;
            // Validate the intervening space as well as the destination. A trap
            // produces a timed idle retry, never a teleport or road crossing.
            for(int i=0;i<7;i++){
                float angle=i==0?0:((i+1)/2)*45*(i%2==1?1:-1)*(seed%2==0?1:-1);
                var direction=Quaternion.AngleAxis(angle,Vector3.up)*away.normalized;
                bool clear=true;for(int j=1;j<=3;j++)if(!safe(origin+direction*(j*.5f))){clear=false;break;}
                if(clear){target=origin+direction*1.5f;return true;}
            }
            return false;
        }
        public static Quaternion Face(Quaternion current,Vector3 delta,float dt)=>delta.sqrMagnitude>.0001f?Quaternion.RotateTowards(current,Quaternion.LookRotation(delta),Mathf.Max(0,dt)*180):current;
        public static Vector3 HeadingStep(Quaternion rotation,Vector3 delta,float speed,float dt)
        {
            delta.y=0;if(delta.sqrMagnitude<.0001f)return Vector3.zero;
            var forward=rotation*Vector3.forward;forward.y=0;forward.Normalize();float aligned=Vector3.Dot(forward,delta.normalized);
            return aligned<.65f?Vector3.zero:forward*Mathf.Min(delta.magnitude,Mathf.Max(0,speed*dt)*aligned);
        }
        public static bool TryGroundedFootprint(Vector3 point,float previousHeight,bool initial,GroundSample ground,System.Func<Vector3,bool> forbidden,System.Func<Vector3,bool> blocked,out Vector3 grounded)
        {
            grounded=point;if(!Finite(point)||!Finite(previousHeight)||!ground(point,out float centre)||!Finite(centre)||(!initial&&Mathf.Abs(centre-previousHeight)>.3f))return false;
            grounded.y=centre;
            if(forbidden(grounded))return false;
            for(int i=0;i<4;i++){
                var edge=point+new Vector3(i<2?-.3f:.3f,0,i%2==0?-.53f:.53f);
                if(!ground(edge,out float height)||!Finite(height)||Mathf.Abs(height-centre)>.27f||forbidden(new Vector3(edge.x,height,edge.z)))return false;
            }
            return !blocked(grounded);
        }
        public static bool IsOwnedTerrain(Collider collider,Transform owner)
        {
            if(!collider||!owner||!collider.transform.IsChildOf(owner)||!(collider is MeshCollider mesh)||!mesh.enabled||!mesh.sharedMesh)return false;
            string name=collider.name;if(name!="Terrain"&&name!="Valley terrain"&&name!="Terrain outside authored pavement")return false;
            var renderer=collider.GetComponent<MeshRenderer>();var filter=collider.GetComponent<MeshFilter>();
            return renderer&&renderer.enabled&&renderer.gameObject.activeInHierarchy&&filter&&filter.sharedMesh==mesh.sharedMesh;
        }
        public static bool TryOwnedTerrainGround(Transform owner,Vector3 point,RaycastHit[] hits,out float height)
        {
            height=0;int count=Physics.RaycastNonAlloc(new Vector3(point.x,point.y+80,point.z),Vector3.down,hits,160,~0,QueryTriggerInteraction.Ignore);
            if(count==hits.Length)return false;bool found=false;float nearest=float.PositiveInfinity;
            for(int i=0;i<count;i++)if(IsOwnedTerrain(hits[i].collider,owner)&&hits[i].distance<nearest){nearest=hits[i].distance;height=hits[i].point.y;found=true;}
            return found;
        }
    }
}
