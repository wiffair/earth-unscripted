using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Authored only, NOT executed. Root may call Run() after independently
    // compiling the staged runtime. This exercises arithmetic/geometry only;
    // it is not a vehicle, mapped-road, native, or performance qualification.
    public static class StigTrafficSafetyContracts
    {
        static int checks;
        static void Need(bool condition,string name){checks++;if(!condition)throw new InvalidOperationException("Traffic contract: "+name);}
        static void Near(double actual,double expected,double tolerance,string name){Need(Math.Abs(actual-expected)<=tolerance,name+": actual="+actual+" expected="+expected);}
        static void Reject(Action action,string name)
        {bool rejected=false;try{action();}catch(ArgumentException){rejected=true;}Need(rejected,name);}
        static Vector3[] Box(Vector3 center,Vector3 size,Quaternion rotation)
        {
            var p=new Vector3[8];for(int i=0;i<8;i++)p[i]=center+rotation*Vector3.Scale(size*.5f,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));return p;
        }
        static bool RoadBox(Vector3 center,Quaternion facing,out float first)
            =>StigRoadTrafficSafety.OverlapsSegment(Box(center,new Vector3(2,1,4),facing),Vector3.zero,Vector3.forward*100,Vector3.right,Vector3.forward,1.1f,.4f,1.5f,2,2,out first);
        public static JObject Run()
        {
            checks=0;
            // Independent energy/reaction values: at20m/s and5m/s²,
            // kinetic stopping distance40m + reaction20m + bumper gap2m.
            Near(StigTrafficStoppingMath.NeededDistance(20,5,1),62,1e-12,"energy plus response distance");
            Near(StigTrafficStoppingMath.MaximumTarget(62,5,1),20,1e-12,"inverse stopping speed");
            Near(StigTrafficStoppingMath.MaximumTarget(2,5,1),0,0,"standstill bumper gap");
            Near(StigTrafficStoppingMath.MaximumTarget(-4,5,1),0,0,"overlapping footprint requires zero target");
            Need(double.IsPositiveInfinity(StigTrafficStoppingMath.NeededDistance(1,0,1)),"zero deceleration has no finite stopping range");
            Near(StigTrafficStoppingMath.MaximumTarget(100,0,1),0,0,"zero braking does not gain optimistic floor");
            Near(StigTrafficStoppingMath.NeededDistance(0,0,1),2,0,"stopped zero-grip distance is standstill clearance");
            // Flat mu1, g10, .65 planner reserve ->6.5m/s².
            Near(StigTrafficStoppingMath.NetDeceleration(10000,1000,1,10,0,0),6.5,1e-12,"grip reserve bound");
            Near(StigTrafficStoppingMath.NetDeceleration(2000,1000,1,10,0,0),2,1e-12,"actual fitted brake capacity bound");
            Near(StigTrafficStoppingMath.NetDeceleration(10000,1000,1,10,6,0),5.2,1e-12,"friction circle leaves8 times .65");
            Near(StigTrafficStoppingMath.NetDeceleration(10000,1000,1,10,0,8),0,0,"downhill exceeds traction, no safe stopping estimate");
            Need(StigTrafficStoppingMath.NetDeceleration(10000,1000,.3,10,0,0)<StigTrafficStoppingMath.NetDeceleration(10000,1000,.8,10,0,0),"wetter current tyre grip reduces available deceleration");
            for(int i=1;i<=8;i++)
            {
                double gap=2+i*15,a=1+i*.7,response=.4+i*.1;
                double speed=StigTrafficStoppingMath.MaximumTarget(gap,a,response);
                Near(StigTrafficStoppingMath.NeededDistance(speed,a,response),gap,1e-9,"finite inverse consistency "+i);
                Need(StigTrafficStoppingMath.MaximumTarget(gap+1,a,response)>speed,"target monotone in actual bumper gap "+i);
                Need(StigTrafficStoppingMath.MaximumTarget(gap,a,response+.2)<speed,"older/longer response reduces target "+i);
                Need(StigTrafficStoppingMath.MaximumTarget(gap,a*.5,response)<speed,"lower actual braking reduces target "+i);
            }
            Need(StigTrafficStoppingMath.NeededDistance(26.069,7.3,1.5)>80,"recorded26mps case needs much more than25m");
            Need(StigTrafficStoppingMath.NeededDistance(44.704,7.3,1.5)>200,"100mph planned response stopping horizon");
            Need(StigRoadTrafficSafety.PlanningPreviewMetres(44.704f,7.3f)>200,"existing producer expands its finite preview for normal response");
            Near(StigRoadTrafficSafety.PlanningPreviewMetres(44.704f,.1f),512,0,"finite producer budget stays512, consumer must lower speed");
            double wetLimit=StigTrafficStoppingMath.MaximumTarget(500,1,1.5);
            Need(wetLimit<44.704,"finite known range cannot authorize100mph on very low grip");
            Near(StigTrafficStoppingMath.AdverseMotionReserve(18,1,3),0,0,"moving leader grants no guaranteed stopping-distance credit");
            Near(StigTrafficStoppingMath.AdverseMotionReserve(0,1,3),0,0,"instant stopped leader grants no travel credit");
            Near(StigTrafficStoppingMath.AdverseMotionReserve(-4,1,3),16,0,"reverse or opposing approach reserves adverse travel");
            Reject(()=>StigTrafficStoppingMath.AdverseMotionReserve(1,1,-1),"negative stopping interval rejected");
            Reject(()=>StigTrafficStoppingMath.NetDeceleration(1,0,1,10,0,0),"zero mass rejected");
            Reject(()=>StigTrafficStoppingMath.NetDeceleration(-1,1000,1,10,0,0),"negative brake force rejected");
            Reject(()=>StigTrafficStoppingMath.NetDeceleration(1,1000,double.NaN,10,0,0),"NaN current tyre grip rejected");
            Reject(()=>StigTrafficStoppingMath.MaximumTarget(10,double.PositiveInfinity,1),"infinite stopping capability rejected");
            Reject(()=>StigTrafficStoppingMath.MaximumTarget(10,1,-1),"negative response rejected");
            Reject(()=>StigTrafficStoppingMath.NeededDistance(-1,1,1),"negative observed speed rejected");
            Reject(()=>StigTrafficStoppingMath.NeededDistance(1,1,1,-1),"negative bumper clearance rejected");
            float along;
            Need(RoadBox(new Vector3(0,.9f,60),Quaternion.identity,out along),"stationary actual same-lane footprint admitted");
            Near(along,58,1e-5,"rear corner produces physical front-to-rear distance, not body center");
            Need(!RoadBox(new Vector3(3.5f,.9f,60),Quaternion.identity,out along),"adjacent lawful lane is physically separate");
            Need(!RoadBox(new Vector3(-3.5f,.9f,60),Quaternion.Euler(0,180,0),out along),"opposing lawful lane is physically separate");
            Need(RoadBox(new Vector3(0,.9f,60),Quaternion.Euler(0,180,0),out along),"physically overlapping opposing actor is a hazard");
            Need(!RoadBox(new Vector3(0,7,60),Quaternion.identity,out along),"identicalXZ separated upper deck is rejected");
            Need(!RoadBox(new Vector3(0,-7,60),Quaternion.identity,out along),"identicalXZ separated lower deck is rejected");
            Need(!RoadBox(new Vector3(0,.9f,-12),Quaternion.identity,out along),"fully behind physical actor rejected");
            Need(RoadBox(new Vector3(0,.9f,40),Quaternion.Euler(0,90,0),out along),"current crossing physical footprint is a hazard");
            Need(!RoadBox(new Vector3(3.5f,.9f,40),Quaternion.Euler(0,45,0),out along),"rotated box whose true corners remain clear is rejected");
            Need(RoadBox(new Vector3(3,.9f,40),Quaternion.Euler(0,45,0),out along),"rotated physical corner overlapping lane is admitted");
            var bendActor=Box(new Vector3(20,.9f,40),new Vector3(2,1,4),Quaternion.Euler(0,90,0));
            Need(!StigRoadTrafficSafety.OverlapsSegment(bendActor,Vector3.zero,new Vector3(0,0,40),Vector3.right,Vector3.forward,1.1f,.4f,1.5f,2,2,out along),"actor is outside pre-bend straight corridor");
            Need(StigRoadTrafficSafety.OverlapsSegment(bendActor,new Vector3(0,0,40),new Vector3(40,0,40),Vector3.back,Vector3.right,1.1f,.4f,1.5f,2,2,out along),"same physical actor is inside actual cached outgoing lane segment");
            Reject(()=>StigRoadTrafficSafety.OverlapsSegment(new Vector3[7],Vector3.zero,Vector3.forward,Vector3.right,Vector3.forward,1,.4f,1.5f,2,2,out along),"incorrect physical corner count rejected");
            return new JObject{["kind"]="pure-stopping-and-physical-box-contracts",["checks"]=checks,["qualification"]="Arithmetic/geometry contracts only. No actual car response, mapped road, native collision, performance, or cold/warm qualification implied."};
        }
    }
}
