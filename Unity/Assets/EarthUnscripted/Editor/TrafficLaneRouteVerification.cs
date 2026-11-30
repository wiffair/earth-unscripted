using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace EarthUnscripted.Editor
{
    public static class TrafficLaneRouteVerification
    {
        public static void Run()
        {
            int checks=0;
            void Check(bool value,string reason){if(!value)throw new Exception(reason);checks++;}
            var approach=new GeoRoad{id="in",start="south",end="junction",width=10,oneWay=1,
                points=new[]{new Vector3(0,0,-30),Vector3.zero},NativeLaneDirections=new[]{1,1,1},
                NativeLaneThroughMap=new[]{-1,0,1},NativeTurnLanes="left|through|right",
                NativeLaneSections=new[]{new RoadLaneSection{station=0,pavedLeft=-6.6f,pavedRight=3.4f,laneEdges=new[]{-6.6f,-3.4f,0,3.4f}}}};
            GeoRoad Exit(string id,Vector3 point)=>new GeoRoad{id=id,start="junction",end=id,width=7,oneWay=1,points=new[]{Vector3.zero,point}};
            var left=Exit("left",Vector3.left*30);var through=Exit("through",Vector3.forward*30);var right=Exit("right",Vector3.right*30);
            var region=new GeoRegion{drivingSide=-1,roads=new[]{approach,left,through,right}};
            // Populate only this fixture's private adjacency; no native world,
            // GameSession, global lane profiles or source publication is touched.
            var adjacency=new System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<GeoRoad>>
            {{"junction",new System.Collections.Generic.List<GeoRoad>{approach,left,through,right}}};
            typeof(GeoRegion).GetField("junctions",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(region,adjacency);
            approach.length=30;left.length=through.length=right.length=30;
            float offset=LaneProfile.LaneCentre(approach,29,1,-1);
            Check(Mathf.Abs(offset+1.7f)<.001f,"LHT guidance must skip added left lane throughMap=-1");
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,offset,1,out var mask)&&mask==GeoRegion.LaneMovement.Through,"Actual continuing lane must use through, not outermost left");
            int direction=1;Check(region.Next(approach,ref direction,new System.Random(1),mask)==through,"Known actual through lane chooses through");
            region.drivingSide=1;
            offset=LaneProfile.LaneCentre(approach,29,1,1);
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,offset,1,out mask)&&mask==GeoRegion.LaneMovement.Right,"RHT guidance resolves actual rightmost lane");
            var go=new GameObject("Isolated actual lane route");
            try
            {
                var car=go.AddComponent<TrafficCar>();typeof(TrafficCar).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(car,null);go.GetComponent<Rigidbody>().position=new Vector3(-1.7f,0,-1);
                var select=typeof(TrafficCar).GetMethod("NextTrafficRoad",BindingFlags.Instance|BindingFlags.NonPublic);
                var args=new object[]{region,approach,1};
                Check((GeoRoad)select.Invoke(car,args)==through,"Body/source-centre helper must choose occupied lane, independent of country side");
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
            approach.NativeLaneDirections=new[]{-1,-1,-1};approach.oneWay=-1;approach.NativeTurnLanesBackward="left|through|right";
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,1.7f,-1,out mask)&&mask==GeoRegion.LaneMovement.Left,"Backward OSM ordinal reverses source lane order");
            approach.oneWay=0;approach.NativeLaneDirections=new[]{-1,0,1};approach.NativeTurnLanes="through";
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,-1.7f,1,out mask),"Shared direction zero cannot become a known travel lane");
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,1.7f,1,out mask)&&mask==GeoRegion.LaneMovement.Through,"Directional count excludes opposing/shared lanes");
            approach.NativeTurnLanes="left|through";
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,1.7f,1,out mask),"Mismatched raw directional token count stays unknown");
            approach.NativeLaneDirections=new[]{1,1,1};approach.oneWay=1;approach.NativeTurnLanes="left|through|right";
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask),"Lane edge is ambiguous");
            approach.NativeLaneSections[0].laneEdges=new[]{-6.6f,-3.4f,-3.4f,3.4f};
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,-3.4f,1,out mask),"Zero width lane cannot be occupied");
            approach.NativeLaneDirections=new[]{1,1};
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask),"Profile/direction count mismatch stays unknown");
            approach.NativeLaneDirections=new[]{1,1,1};
            approach.NativeLaneSections=null;approach.NativeTravelWidth=9;
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask)&&mask==GeoRegion.LaneMovement.Through,"Justified uniform directions use existing scalar running width");
            approach.NativeTurnLanes="left||right";
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask)&&mask==GeoRegion.LaneMovement.All,"Empty actual lane token is unrestricted");
            approach.NativeLaneDirections=null;
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask),"Bare uniform width never fabricates lane count");
            approach.NativeLaneDirections=new[]{1};approach.NativeTravelWidth=3.4f;
            foreach(string token in new[]{"slight_left","sharp_left","left"})
            {approach.NativeTurnLanes=token;Check(TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask)&&mask==GeoRegion.LaneMovement.Left,"Left alias "+token);}
            foreach(string token in new[]{"slight_right","sharp_right","right"})
            {approach.NativeTurnLanes=token;Check(TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask)&&mask==GeoRegion.LaneMovement.Right,"Right alias "+token);}
            approach.NativeTurnLanes="left;through";
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask)&&mask==(GeoRegion.LaneMovement.Left|GeoRegion.LaneMovement.Through),"Mixed supported arrows combine");
            approach.NativeTurnLanes="left;mystery";
            Check(!TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask),"Mixed unsupported arrows stay unknown");
            foreach(string token in new[]{"none","merge_to_left","merge_to_right","none;through",""})
            {
                approach.NativeTurnLanes=token;
                bool known=TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask);
                Check(token==""?!known:known&&mask==GeoRegion.LaneMovement.All,"Merge/none never imply compulsory turn: "+token);
            }
            approach.NativeTurnLanes="reverse";
            Check(TrafficCar.TryTrafficLaneMovement(approach,29,0,1,out mask)&&mask==GeoRegion.LaneMovement.Reverse,"Reverse remains distinct from left/right");
            direction=1;int before=direction;
            Check(region.Next(approach,ref direction,new System.Random(1),mask)==null&&direction==before,"Only invalid exits must wait, without illegal fallback or direction mutation");
            adjacency["junction"].Remove(through);direction=1;
            Check(region.Next(approach,ref direction,new System.Random(1),GeoRegion.LaneMovement.Through)==null&&direction==1,"Absent permitted published exit waits even with other turns available");
            left.oneWay=-1;direction=1;
            Check(region.Next(approach,ref direction,new System.Random(1),GeoRegion.LaneMovement.Left)==null,"A permitted arrow never overrides exit oneway legality");
            Debug.Log("TRAFFIC LANE ROUTE PASS "+checks);
        }
        public static void Batch(){try{Run();EditorApplication.Exit(0);}catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}}
    }
}
