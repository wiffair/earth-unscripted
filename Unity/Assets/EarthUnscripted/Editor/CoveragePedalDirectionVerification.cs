using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;
namespace EarthUnscripted.Editor
{
    public static class CoveragePedalDirectionVerification
    {
        public static JObject RunContracts()
        {
            int checks=0;void Need(bool okay,string why){checks++;if(!okay)throw new InvalidDataException("Coverage pedal direction: "+why);}
            // Real automatic pedal state machine is the oracle, including its
            // handbrake and simultaneous-pedal direction-change refusal.
            float[] velocities={0,.1f,.35f,.351f,-.35f,-.351f};
            float[,] inputs={{0,0},{1,0},{0,1},{1,1}};
            for(int mode=0;mode<3;mode++)for(int initial=0;initial<2;initial++)for(int held=0;held<2;held++)
            foreach(float speed in velocities)for(int pair=0;pair<4;pair++)
            {
                var pedals=new AutomaticPedals();bool reverse=initial!=0;
                pedals.TickExplicit(0,0,reverse);
                float throttle=inputs[pair,0],brake=inputs[pair,1];bool explicitPedals=mode!=0;
                var v=Vector3.forward*speed;
                var heading=AutomaticWorldHost.CoverageTravelHeading(v,Vector3.forward,throttle,brake,reverse,held,explicitPedals);
                if(explicitPedals)pedals.TickExplicit(throttle,brake,reverse);
                else pedals.Tick(throttle,brake,speed,.5f,held!=0);
                float expected=v.sqrMagnitude>.35f*.35f?Mathf.Sign(speed):pedals.Reverse?-1:1;
                Need(heading.z*expected>.99f,$"mode{mode}/reverse{initial}/held{held}/speed{speed}/pair{pair} matches actual pedal direction or momentum");
            }
            Need(AutomaticWorldHost.CoverageTravelHeading(Vector3.zero,Vector3.forward,0,1,false).z<-.99f,"legacy unheld automatic reverse intent before transition retained");
            var before=new AutomaticPedals();before.Tick(0,1,0,.1f,false);Need(!before.Reverse&&AutomaticWorldHost.CoverageTravelHeading(Vector3.zero,Vector3.forward,0,1,before.Reverse,0,false).z<-.99f,"unheld Auto forecasts real pending reverse transition");
            var root=new GameObject("Coverage readonly publication contract");
            try
            {
                var car=root.AddComponent<VehicleController>();
                Need(!car.CoveragePedalsResolved,"unstepped vehicle explicitly has no consumed-control snapshot");
                var capture=typeof(VehicleController).GetMethod("CaptureCoveragePedalState",BindingFlags.Instance|BindingFlags.NonPublic);
                Need(capture!=null,"actual vehicle publication method present");
                // Values produced by normal StartLocked/StreamingBrake after
                // zero raw controls: throttle0, brake1, handbrake1, automatic.
                capture.Invoke(car,new object[]{0f,1f,1f,false});
                Need(car.CoveragePedalsResolved&&car.CoverageThrottle==0&&car.CoverageBrake==1&&car.CoverageHandbrake==1&&!car.CoverageExplicitPedals,"effective StartLocked/streaming hold snapshot preserved");
                Need(AutomaticWorldHost.CoverageTravelHeading(Vector3.zero,Vector3.forward,car.CoverageThrottle,car.CoverageBrake,false,car.CoverageHandbrake,car.CoverageExplicitPedals).z>.99f,"effective injected safety hold forecasts forward actual gear");
                capture.Invoke(car,new object[]{0f,1f,0f,true});
                Need(car.CoverageExplicitPedals&&car.CoverageHandbrake==0&&car.CoverageBrake==1,"latest actual explicit routing replaces prior snapshot");
                Need(AutomaticWorldHost.CoverageTravelHeading(Vector3.zero,Vector3.forward,car.CoverageThrottle,car.CoverageBrake,true,car.CoverageHandbrake,car.CoverageExplicitPedals).z<-.99f,"explicit reverse gear remains reverse while braking");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            return new JObject{["status"]="passed",["checks"]=checks,["scope"]="Actual AutomaticPedals direction oracle across Auto/Semi/Manual, handbrake, simultaneous pedals, forward/reverse and moving momentum; readonly effective-control publication contract. Simulated safety-resolved values exercise publication, not a real FixedUpdate guard execution. Native formerly-starved road continuation still required."};
        }
    }
}
