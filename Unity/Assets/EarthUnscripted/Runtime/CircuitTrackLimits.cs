using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    // Sporting legality only. This never changes wheel contact, friction, support or forces.
    public static class CircuitTrackLimits
    {
        public const string Recipe="mapped-circuit-rendered-white-outer-edge-four-tyre-bands-v1";
        public const string GeometrySource="GeoWorld.CircuitSteps: mitered Region.route, Region.roads[0].width/2 minus .08m (outer white paint edge)";
        public readonly struct WheelObservation
        {
            public readonly bool Known,TouchesTrack,Grounded;public readonly Vector3 Centre,First,Second,ContactPoint;
            public string Classification=>!Known?"unknown":TouchesTrack?"inside-or-touching-white-line":"wholly-outside";
            public WheelObservation(bool known,bool touches,bool grounded,Vector3 centre,Vector3 first,Vector3 second,Vector3 contact)
            {Known=known;TouchesTrack=touches;Grounded=grounded;Centre=centre;First=first;Second=second;ContactPoint=contact;}
        }
        public readonly struct Observation
        {
            public readonly WheelObservation Wheel0,Wheel1,Wheel2,Wheel3;
            public bool Known=>Wheel0.Known&&Wheel1.Known&&Wheel2.Known&&Wheel3.Known;
            public bool AllFourOutside=>Known&&!Wheel0.TouchesTrack&&!Wheel1.TouchesTrack&&!Wheel2.TouchesTrack&&!Wheel3.TouchesTrack;
            public WheelObservation Wheel(int index)=>index==0?Wheel0:index==1?Wheel1:index==2?Wheel2:Wheel3;
            public Observation(WheelObservation a,WheelObservation b,WheelObservation c,WheelObservation d){Wheel0=a;Wheel1=b;Wheel2=c;Wheel3=d;}
        }
        sealed class Boundary
        {
            readonly CircuitQuadLookup lookup=new CircuitQuadLookup();
            public readonly Vector3[] LeftStart,RightStart,LeftEnd,RightEnd;public readonly bool Known;
            public Boundary(RoutePath route)
            {
                var region=route?.Region;var points=region?.route;
                // Authored/replacement art has its own lines; do not silently substitute asphalt edges.
                if(region==null||!region.circuit||region.CircuitScenery!=null||region.CircuitRoadSurfaces!=null||points==null||points.Length<4||region.roads==null||region.roads.Length==0||CircuitReplacementArt.Enabled)return;
                float extent=region.roads[0].width*.5f-.08f;if(!Finite(extent)||extent<=0)return;
                LeftStart=new Vector3[points.Length-1];RightStart=new Vector3[points.Length-1];LeftEnd=new Vector3[points.Length-1];RightEnd=new Vector3[points.Length-1];
                for(int i=0;i<points.Length-1;i++)
                {
                    var p=points[i];var q=points[i+1];var direction=(q-p).normalized;
                    var before=i>0?(p-points[i-1]).normalized:(points[points.Length-1]-points[points.Length-2]).normalized;
                    var after=i+2<points.Length?(points[i+2]-q).normalized:(points[1]-points[0]).normalized;
                    var a=Vector3.Cross(Vector3.up,(before+direction).normalized).normalized;var b=Vector3.Cross(Vector3.up,(direction+after).normalized).normalized;
                    a/=Mathf.Max(.65f,Vector3.Dot(a,Vector3.Cross(Vector3.up,direction).normalized));b/=Mathf.Max(.65f,Vector3.Dot(b,Vector3.Cross(Vector3.up,direction).normalized));
                    // Exact outer vertices of the painted quads; boundary line itself remains legal.
                    LeftStart[i]=p-a*extent;RightStart[i]=p+a*extent;LeftEnd[i]=q-b*extent;RightEnd[i]=q+b*extent;lookup.Add(i,LeftStart[i],RightStart[i],RightEnd[i],LeftEnd[i]);
                }
                Known=true;
            }
            public float DistanceToTrack(Vector3 first,Vector3 second)
            {
                float nearest=20; // Diagnostic depth saturates outside the local40m search.
                foreach(int index in lookup.Near(first-new Vector3(20,0,20),second+new Vector3(20,0,20)))
                    nearest=Mathf.Min(nearest,BandDistanceToQuad(first,second,LeftStart[index],RightStart[index],RightEnd[index],LeftEnd[index]));
                return nearest;
            }
            public bool Touches(Vector3 first,Vector3 second)
            {
                foreach(int i in lookup.Near(first,second))
                {
                    var a=LeftStart[i];var b=RightStart[i];var c=RightEnd[i];var d=LeftEnd[i];
                    if(Mathf.Max(first.x,second.x)<Mathf.Min(a.x,Mathf.Min(b.x,Mathf.Min(c.x,d.x)))-Tolerance||Mathf.Min(first.x,second.x)>Mathf.Max(a.x,Mathf.Max(b.x,Mathf.Max(c.x,d.x)))+Tolerance||Mathf.Max(first.z,second.z)<Mathf.Min(a.z,Mathf.Min(b.z,Mathf.Min(c.z,d.z)))-Tolerance||Mathf.Min(first.z,second.z)>Mathf.Max(a.z,Mathf.Max(b.z,Mathf.Max(c.z,d.z)))+Tolerance)continue;
                    if(BandTouchesQuad(first,second,a,b,c,d))return true;
                }
                return false;
            }
        }
        // A numerical tolerance (0.1mm), not the previous .85m car-centre allowance.
        const float Tolerance=.0001f;
        static readonly ConditionalWeakTable<RoutePath,Boundary> Boundaries=new ConditionalWeakTable<RoutePath,Boundary>();
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        static bool Finite(Vector3 p)=>Finite(p.x)&&Finite(p.y)&&Finite(p.z);
        public static Observation Observe(RoutePath route,VehicleController car)
        {
            if(route==null||!car||!car.Body)return default;
            var boundary=Boundaries.GetValue(route,r=>new Boundary(r));
            WheelObservation Wheel(int i)
            {
                var anchor=VehicleGeometry.Anchor(car.Metrics.Model,i);
                // Read the current suspension wheel centre, never an old airborne ray hit.
                if(car.Visual&&car.Visual.Wheels!=null&&car.Visual.Wheels.Length==4&&car.Visual.Wheels[i])anchor=car.Visual.Wheels[i].localPosition;
                else anchor.y=car.Metrics.FullyExtendedWheelLocalY;
                var centre=car.Body.position+car.Body.rotation*anchor;
                var across=car.Body.rotation*(Quaternion.Euler(0,i%2==1?car.Steering:0,0)*Vector3.right);
                var first=centre-across*(car.Metrics.TyreWidthAt(i)*.5f);var second=centre+across*(car.Metrics.TyreWidthAt(i)*.5f);
                bool known=boundary.Known&&!CircuitReplacementArt.Enabled&&Finite(centre)&&Finite(first)&&Finite(second);
                return new WheelObservation(known,known&&boundary.Touches(first,second),car.WheelGrounded[i],centre,first,second,car.ContactPoints[i]);
            }
            return new Observation(Wheel(0),Wheel(1),Wheel(2),Wheel(3));
        }
        // Minimum XZ clearance from any tyre band to the exact painted footprint.
        // Membership remains the authoritative four-wheel test; this depth only
        // scales local learning feedback, with a20m diagnostic saturation.
        public static float OutsideDepthMetres(RoutePath route,Observation observation)
        {
            if(!observation.Known||!observation.AllFourOutside)return 0;
            var boundary=Boundaries.GetValue(route,value=>new Boundary(value));float depth=20;
            for(int index=0;index<4;index++){var wheel=observation.Wheel(index);depth=Mathf.Min(depth,boundary.DistanceToTrack(wheel.First,wheel.Second));}
            return depth;
        }
        public static float BandDistanceToQuad(Vector3 first,Vector3 second,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            if(BandTouchesQuad(first,second,a,b,c,d))return 0;
            float Distance(Vector3 point,Vector3 start,Vector3 end)
            {
                var direction=new Vector2(end.x-start.x,end.z-start.z);var delta=new Vector2(point.x-start.x,point.z-start.z);
                float fraction=direction.sqrMagnitude>1e-10f?Mathf.Clamp01(Vector2.Dot(delta,direction)/direction.sqrMagnitude):0;
                return (delta-direction*fraction).magnitude;
            }
            float Edge(Vector3 start,Vector3 end)=>Mathf.Min(Distance(first,start,end),Distance(second,start,end),Distance(start,first,second),Distance(end,first,second));
            return Mathf.Min(Edge(a,b),Edge(b,c),Edge(c,d),Edge(d,a));
        }
        public static bool PlannedTyreTouchesTrack(RoutePath route,Vector3 first,Vector3 second)
        {
            if(route==null)return false;var boundary=Boundaries.GetValue(route,r=>new Boundary(r));
            return boundary.Known&&boundary.Touches(first,second);
        }
        // Public pure geometry entry point for coordinator-owned deterministic checks.
        public static bool BandTouchesQuad(Vector3 first,Vector3 second,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {return InTriangle(first,a,b,c)||InTriangle(first,a,c,d)||InTriangle(second,a,b,c)||InTriangle(second,a,c,d)||Intersects(first,second,a,b)||Intersects(first,second,b,c)||Intersects(first,second,c,d)||Intersects(first,second,d,a);}
        static float Cross(Vector3 a,Vector3 b,Vector3 c)=>(b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x);
        static bool InTriangle(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {if(Mathf.Abs(Cross(a,b,c))<Tolerance)return false;float x=Cross(a,b,p),y=Cross(b,c,p),z=Cross(c,a,p);return !(Mathf.Min(x,Mathf.Min(y,z)) < -Tolerance && Mathf.Max(x,Mathf.Max(y,z))>Tolerance);}
        static bool Intersects(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            if(Mathf.Max(a.x,b.x)<Mathf.Min(c.x,d.x)-Tolerance||Mathf.Max(c.x,d.x)<Mathf.Min(a.x,b.x)-Tolerance||Mathf.Max(a.z,b.z)<Mathf.Min(c.z,d.z)-Tolerance||Mathf.Max(c.z,d.z)<Mathf.Min(a.z,b.z)-Tolerance)return false;
            float x=Cross(a,b,c),y=Cross(a,b,d),z=Cross(c,d,a),w=Cross(c,d,b);
            return (x<=Tolerance&&y>=-Tolerance||y<=Tolerance&&x>=-Tolerance)&&(z<=Tolerance&&w>=-Tolerance||w<=Tolerance&&z>=-Tolerance);
        }
        static JArray XYZ(Vector3 p)=>new JArray(p.x,p.y,p.z);
        public static JObject Json(Observation observation)
        {
            var wheels=new JArray();for(int i=0;i<4;i++){var w=observation.Wheel(i);wheels.Add(new JObject{["wheel"]=i,["classification"]=w.Classification,["known"]=w.Known,["touchesTrackOrWhiteLine"]=w.TouchesTrack,["grounded"]=w.Grounded,["currentWheelCentre"]=XYZ(w.Centre),["tyreBandFirst"]=XYZ(w.First),["tyreBandSecond"]=XYZ(w.Second),["previousSolverContactPoint"]=XYZ(w.ContactPoint)});}
            return new JObject{["recipe"]=Recipe,["geometrySource"]=GeometrySource,["known"]=observation.Known,["allFourOutsideSimultaneously"]=observation.AllFourOutside,["footprintQualification"]="Modelled tyre-width band projected in XZ using current Rigidbody pose, suspension wheel centres and front steering. Longitudinal finite contact patch is not simulated. Grounded flags do not decide sporting track limits. Previous solver contact point is diagnostic only.",["wheels"]=wheels};
        }
    }
}
