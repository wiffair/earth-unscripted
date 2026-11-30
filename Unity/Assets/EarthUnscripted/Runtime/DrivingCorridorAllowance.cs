using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace EarthUnscripted
{
    public enum DrivingCorridorKind { Street, Circuit }

    // Planning allowance only: actual collider support and sporting observations
    // remain authoritative. Street never borrows a circuit's kerb/runoff allowance.
    // Profiled circuits query the same triangles used by GeoWorld. Unreferenced
    // mapped circuits retain the legacy flat-strip dimensions below.
    public static class DrivingCorridorAllowance
    {
        public const float StreetBodyReserveMetres=.25f, CircuitTyreReserveMetres=.10f;
        public const float MappedKerbWidthMetres=.75f, MappedKerbLiftMetres=.035f, WhiteLineInsetMetres=.08f;
        public static DrivingCorridorKind Kind(RoutePath route)=>route?.Region?.circuit==true?DrivingCorridorKind.Circuit:DrivingCorridorKind.Street;
        public static bool UsesSupportedKerbs(RoutePath route)=>Kind(route)==DrivingCorridorKind.Circuit&&route.IsClosed&&
            route.Region.CircuitScenery==null&&route.Region.CircuitRoadSurfaces==null&&!CircuitReplacementArt.Enabled;
        public static bool UsesSupportedKerbs(RoutePath route,RacingTrajectoryV2.Options options)=>
            options.AllowCircuitKerbs&&UsesSupportedKerbs(route);

        // Estimated chassis reserve for pitch/roll on a kerb, in metres. Sporting
        // white-line legality is unchanged; this only admits a physical line.
        const float KerbChassisReserveMetres = .025f;
        internal static bool KerbClearanceAllows(float loadedClearanceMetres,float kerbRiseMetres)=>
            loadedClearanceMetres>=kerbRiseMetres+KerbChassisReserveMetres;
        internal static bool CanVehiclePlanKerbs(RoutePath route,VehicleController car)
        {
            if(!UsesSupportedKerbs(route))return false;
            var metric=car.Metrics;
            float clearance=metric.RestRootHeight(car.Body.mass,car.SpringFactor)+metric.BodyColliderY-metric.BodyColliderHeight*.5f;
            var geometry=CircuitKerbGeometry.For(route.Region);
            float rise=geometry!=null?geometry.MaximumRiseMetres:MappedKerbLiftMetres;
            return KerbClearanceAllows(clearance,rise);
        }
        public static float CentreLimit(float halfRoadWidth,float halfBodyWidth,float halfTrack,float halfTyre,bool circuitKerbs)
        {
            if(!circuitKerbs)return halfRoadWidth-halfBodyWidth-StreetBodyReserveMetres;
            float supported=halfRoadWidth+MappedKerbWidthMetres-halfTrack-halfTyre-CircuitTyreReserveMetres;
            float sporting=halfRoadWidth-WhiteLineInsetMetres+halfTrack+halfTyre-CircuitTyreReserveMetres;
            return Mathf.Min(supported,sporting);
        }
        public static float CentreLimit(RoutePath route,float source,RacingTrajectoryV2.Options options)=>
            Mathf.Max(CentreLimit(route,source,options,-1),CentreLimit(route,source,options,1));
        // The two sides can have different kerb widths or no kerb at all.
        public static float CentreLimit(RoutePath route,float source,RacingTrajectoryV2.Options options,int side)
        {
            var profiled=UsesSupportedKerbs(route,options)?CircuitKerbGeometry.For(route.Region):null;
            if(profiled==null)return CentreLimit(route.Width(source)*.5f,options.HalfCarWidth,options.HalfTrackMetres,options.HalfTyreWidthMetres,UsesSupportedKerbs(route,options));
            float half=route.Width(source)*.5f;
            float supported=half+profiled.WidthAt(source,side)-options.HalfTrackMetres-options.HalfTyreWidthMetres-CircuitTyreReserveMetres;
            float sporting=half-WhiteLineInsetMetres+options.HalfTrackMetres+options.HalfTyreWidthMetres-CircuitTyreReserveMetres;
            return Mathf.Min(supported,sporting);
        }

        public static bool AdmitFootprint(RoutePath route,Vector3 centre,Vector3 tangent,RacingTrajectoryV2.Options options,out float height)
        {
            var right=Vector3.Cross(Vector3.up,tangent);
            if(!UsesSupportedKerbs(route,options))
                return RuntimeQaSilverstoneComparison.CircuitPavement(route,centre,out height)&&
                    RuntimeQaSilverstoneComparison.CircuitPavement(route,centre+right*(options.HalfCarWidth+StreetBodyReserveMetres),out _)&&
                    RuntimeQaSilverstoneComparison.CircuitPavement(route,centre-right*(options.HalfCarWidth+StreetBodyReserveMetres),out _);
            height=0;
            bool atLeastOneTyreTouchesTrack=false;
            for(int axle=-1;axle<=1;axle+=2)for(int side=-1;side<=1;side+=2)
            {
                var wheel=centre+tangent*(axle*options.HalfWheelbaseMetres)+right*(side*options.HalfTrackMetres);
                var first=wheel-right*options.HalfTyreWidthMetres;
                var second=wheel+right*options.HalfTyreWidthMetres;
                if(!Support(route,first,out _)||!Support(route,second,out _))return false;
                atLeastOneTyreTouchesTrack|=CircuitTrackLimits.PlannedTyreTouchesTrack(route,first,second);
            }
            return atLeastOneTyreTouchesTrack&&Support(route,centre,out height);
        }

        static readonly ConditionalWeakTable<RoutePath,Kerbs> cache=new ConditionalWeakTable<RoutePath,Kerbs>();
        public static bool Support(RoutePath route,Vector3 point,out float height)
        {
            if(RuntimeQaSilverstoneComparison.CircuitPavement(route,point,out height))return true;
            if(!UsesSupportedKerbs(route))return false;
            var profiled=CircuitKerbGeometry.For(route.Region);
            return profiled!=null?profiled.Height(point,out height):cache.GetValue(route,r=>new Kerbs(r)).Height(point,out height);
        }
        sealed class Kerbs
        {
            readonly CircuitQuadLookup lookup=new CircuitQuadLookup();
            readonly Vector3[] insideStart,outsideStart,insideEnd,outsideEnd;
            public Kerbs(RoutePath route)
            {
                var points=route.Region.route;int segments=points.Length-1;
                insideStart=new Vector3[segments*2];outsideStart=new Vector3[segments*2];insideEnd=new Vector3[segments*2];outsideEnd=new Vector3[segments*2];
                float half=route.Region.roads[0].width*.5f;
                for(int index=0;index<segments;index++)
                {
                    var p=points[index];var q=points[index+1];var direction=(q-p).normalized;
                    var before=index>0?(p-points[index-1]).normalized:(points[points.Length-1]-points[points.Length-2]).normalized;
                    var after=index+2<points.Length?(points[index+2]-q).normalized:(points[1]-points[0]).normalized;
                    var a=Vector3.Cross(Vector3.up,(before+direction).normalized).normalized;
                    var b=Vector3.Cross(Vector3.up,(direction+after).normalized).normalized;
                    a/=Mathf.Max(.65f,Vector3.Dot(a,Vector3.Cross(Vector3.up,direction).normalized));
                    b/=Mathf.Max(.65f,Vector3.Dot(b,Vector3.Cross(Vector3.up,direction).normalized));
                    for(int side=0;side<2;side++)
                    {
                        float sign=side==0?-1:1;int slot=index*2+side;var lift=Vector3.up*MappedKerbLiftMetres;
                        insideStart[slot]=p+a*(half*sign)+lift;outsideStart[slot]=p+a*((half+MappedKerbWidthMetres)*sign)+lift;
                        insideEnd[slot]=q+b*(half*sign)+lift;outsideEnd[slot]=q+b*((half+MappedKerbWidthMetres)*sign)+lift;lookup.Add(slot,insideStart[slot],outsideStart[slot],outsideEnd[slot],insideEnd[slot]);
                    }
                }
            }
            public bool Height(Vector3 point,out float height)
            {
                foreach(int slot in lookup.Near(point,point))
                {
                    var a=insideStart[slot];var b=outsideStart[slot];var c=outsideEnd[slot];var d=insideEnd[slot];
                    if(point.x<Mathf.Min(a.x,Mathf.Min(b.x,Mathf.Min(c.x,d.x)))-.001f||point.x>Mathf.Max(a.x,Mathf.Max(b.x,Mathf.Max(c.x,d.x)))+.001f||
                        point.z<Mathf.Min(a.z,Mathf.Min(b.z,Mathf.Min(c.z,d.z)))-.001f||point.z>Mathf.Max(a.z,Mathf.Max(b.z,Mathf.Max(c.z,d.z)))+.001f)continue;
                    if(Triangle(point,a,b,c,out height)||Triangle(point,a,c,d,out height))return true;
                }
                height=0;return false;
            }
            static bool Triangle(Vector3 point,Vector3 a,Vector3 b,Vector3 c,out float height)
            {
                float denominator=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
                if(Mathf.Abs(denominator)<1e-8f){height=0;return false;}
                float first=((b.z-c.z)*(point.x-c.x)+(c.x-b.x)*(point.z-c.z))/denominator;
                float second=((c.z-a.z)*(point.x-c.x)+(a.x-c.x)*(point.z-c.z))/denominator;
                float third=1-first-second;height=first*a.y+second*b.y+third*c.y;
                return first>=-.0001f&&second>=-.0001f&&third>=-.0001f;
            }
        }
    }
}
