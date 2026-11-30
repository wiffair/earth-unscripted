using System;
using System.Reflection;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    // Query-only fixtures: no career, player process or physics simulation.
    public static class RecoveryPlacementVerification
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool value,string label){if(!value)throw new InvalidOperationException("RECOVERY PLACEMENT FAIL "+label);checks++;}
        sealed class Fixture:IDisposable
        {
            public readonly GameObject Root=new GameObject("Recovery placement fixture");
            public readonly VehicleController Car;
            public readonly Vector3 Ground=new Vector3(45000,1000,45000);
            public Fixture(int model=0,Quaternion? grade=null)
            {
                var slope=grade??Quaternion.identity;
                Box("Static road",Ground-slope*Vector3.up*.5f,new Vector3(150,1,150),slope);
                var root=new GameObject("Transactional placement car");root.transform.SetParent(Root.transform);root.layer=8;root.transform.position=Ground+Vector3.up*.7f;
                var box=root.AddComponent<BoxCollider>();box.center=new Vector3(0,.86f,0);box.size=new Vector3(1.95f,.85f,4.15f);
                var visual=root.AddComponent<CarVisual>();visual.Build(Color.white,true,model);
                Car=root.AddComponent<VehicleController>();typeof(VehicleController).GetMethod("Awake",Hidden).Invoke(Car,null);Car.Visual=visual;Car.ApplyTuning(new OwnedCar{model=model,damage=7});Car.enabled=false;
                Physics.SyncTransforms();
            }
            public GameObject Box(string name,Vector3 point,Vector3 size,Quaternion? rotation=null,bool moving=false,int layer=0)
            {
                var obj=new GameObject(name);obj.transform.SetParent(Root.transform);obj.transform.SetPositionAndRotation(point,rotation??Quaternion.identity);obj.layer=layer;obj.AddComponent<BoxCollider>().size=size;
                if(moving)obj.AddComponent<Rigidbody>().isKinematic=true;
                Physics.SyncTransforms();return obj;
            }
            public void Dispose(){Geometry.ReleaseMeshes(Root);UnityEngine.Object.DestroyImmediate(Root);}
        }
        static void RefusedWithoutMutation(Fixture f,Vector3 hint,string label)
        {
            var car=f.Car;var p=car.Body.position;var q=car.Body.rotation;
            car.Body.linearVelocity=new Vector3(1,2,3);car.Body.angularVelocity=new Vector3(.1f,.2f,.3f);
            var v=car.Body.linearVelocity;var w=car.Body.angularVelocity;
            var contacts=(Vector3[])car.ContactPoints.Clone();var springs=(float[])((float[])typeof(VehicleController).GetField("compression",Hidden).GetValue(car)).Clone();
            Check(!car.TryInitializeSupportedRest(hint,Quaternion.identity,out _,out _),label+" refused");
            Check(car.Body.position==p&&car.Body.rotation==q&&car.Body.linearVelocity==v&&car.Body.angularVelocity==w,label+" preserves pose/motion");
            for(int i=0;i<4;i++)Check(car.ContactPoints[i]==contacts[i]&&((float[])typeof(VehicleController).GetField("compression",Hidden).GetValue(car))[i]==springs[i],label+" preserves suspension "+i);
            Check(car.Damage==7,label+" retains damage");
        }
        public static void Run()
        {
            checks=0;
            foreach(int model in new[]{0,1,2,3})using(var f=new Fixture(model))
            {
                Check(f.Car.TryInitializeSupportedRest(f.Ground,Quaternion.identity,out var why,out _),"clear built-in "+model+": "+why);
                var position=f.Car.Body.position;
                Check(f.Car.TryInitializeSupportedRest(f.Ground+Vector3.forward*5,Quaternion.identity,out _,out _,false)&&f.Car.Body.position==position,"dry candidate does not move model "+model);
                f.Box("Busy lane vehicle",f.Ground+Vector3.up*.9f,new Vector3(2,1.2f,5),moving:true,layer:8);
                RefusedWithoutMutation(f,f.Ground,"busy lane model "+model);
            }
            using(var f=new Fixture())
            {
                Check(f.Car.TryInitializeSupportedRest(f.Ground,Quaternion.identity,out _,out _),"initial rest before wheel obstacle");
                var anchor=VehicleGeometry.Anchor(0,3);
                // This small obstacle is below/alongside the chassis, clear of
                // the support ray itself, but intersects the final front tyre.
                f.Box("Low wheel obstruction",f.Ground+new Vector3(anchor.x,.2f,anchor.z+.25f),new Vector3(.1f,.15f,.1f));
                RefusedWithoutMutation(f,f.Ground,"wheel envelope");
            }
            foreach(int layer in new[]{0,8})using(var f=new Fixture())
            {
                f.Box("Other vehicle roof",f.Ground+Vector3.up*.5f,new Vector3(3,.5f,6),moving:true,layer:layer);
                RefusedWithoutMutation(f,f.Ground+Vector3.up*.75f,"vehicle roof layer "+layer);
            }
            using(var f=new Fixture())
            {
                f.Box("Real upper deck",f.Ground+Vector3.up*7.5f,new Vector3(100,1,100));
                Check(f.Car.TryInitializeSupportedRest(f.Ground,Quaternion.identity,out _,out _),"lower level remains selectable below bridge");
                Check(f.Car.TryInitializeSupportedRest(f.Ground+Vector3.up*8,Quaternion.identity,out _,out _),"legitimate upper deck remains selectable");
                RefusedWithoutMutation(f,f.Ground+Vector3.up*4,"missing intermediate level cannot use either deck");
            }
            using(var f=new Fixture(1))
            {
                f.Box("Confined low canopy",f.Ground+Vector3.up*1.65f,new Vector3(4,.1f,8));
                RefusedWithoutMutation(f,f.Ground,"canopy above chassis");
            }
            using(var f=new Fixture(1,Quaternion.Euler(8,0,6)))
                Check(f.Car.TryInitializeSupportedRest(f.Ground,Quaternion.identity,out _,out _),"supported compound slope remains valid");
            using(var f=new Fixture())
            {
                Check(f.Car.TryInitializeSupportedRest(f.Ground,Quaternion.identity,out _,out _),"circuit rollback initial rest");
                var holder=new GameObject("Inactive isolated hire transaction fixture");holder.SetActive(false);holder.transform.SetParent(f.Root.transform);
                var session=holder.AddComponent<GameSession>();var world=holder.AddComponent<WorldBuilder>();
                var profile=new PlayerProfile();profile.garage.Active.model=0;profile.garage.Active.damage=7;
                typeof(GameSession).GetProperty("Profile").SetValue(session,profile);typeof(GameSession).GetProperty("Car").SetValue(session,f.Car);typeof(GameSession).GetProperty("World").SetValue(session,world);
                var target=f.Ground+Vector3.forward*30;var region=new GeoRegion{circuit=true,route=new[]{target,target+Vector3.forward*50}};
                typeof(WorldBuilder).GetProperty("Route").SetValue(world,new RoutePath(region));
                var occupied=f.Box("Occupied circuit hire grid",target+Vector3.up*.9f,new Vector3(3,1.2f,6),moving:true,layer:8);
                var position=f.Car.Body.position;var rotation=f.Car.Body.rotation;f.Car.Body.linearVelocity=new Vector3(.1f,.2f,.3f);var velocity=f.Car.Body.linearVelocity;
                var apply=typeof(GameSession).GetMethod("ApplyCircuitCar",Hidden);var arguments=new object[]{new OwnedCar{model=1},null};
                Check(!(bool)apply.Invoke(session,arguments),"occupied circuit hire is refused");
                Check(f.Car.Body.position==position&&f.Car.Body.rotation==rotation&&f.Car.Body.linearVelocity==velocity&&f.Car.Damage==7,"failed hire preserves original car pose/motion/condition");
                UnityEngine.Object.DestroyImmediate(occupied);Physics.SyncTransforms();arguments=new object[]{new OwnedCar{model=1},null};
                Check((bool)apply.Invoke(session,arguments),"clear circuit hire commits supported grid placement: "+arguments[1]);
                Check(Vector3.ProjectOnPlane(f.Car.Body.position-target,Vector3.up).magnitude<.01f,"successful hire reaches selected grid without unchecked teleport");
            }
            Debug.Log("RECOVERY_PLACEMENT_PASS "+checks+" static support, body/tyres, levels and transactional failures; native traffic/large imported vehicle acceptance pending");
        }
    }
}
