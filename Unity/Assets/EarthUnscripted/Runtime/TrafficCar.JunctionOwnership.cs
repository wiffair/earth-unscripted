using UnityEngine;
namespace EarthUnscripted
{
    public sealed partial class TrafficCar
    {
        bool JunctionPavingOwner(GeoRegion.VehicleRoadProjection projection,bool targetOnly)
            =>!targetOnly&&JunctionPavingOwner(projection.JunctionPaving,projection.Road);
        bool JunctionPavingOwner(NewbridgePrototype.NewbridgeWorld.PavingPatch patch,GeoRoad road)
        {
            if(patch?.Ownership==null)return false;
            var source=junctionPhysicalSource;var target=networkRoad;
            if(source==null||target==null||road==null||source.layer!=target.layer||source.bridge!=target.bridge||source.tunnel!=target.tunnel)return false;
            string node=junctionPhysicalDirection>0?source.end:source.start;
            if(string.IsNullOrEmpty(node)||node!=(Direction>0?target.start:target.end))return false;
            var owner=patch.Ownership;
            if(source.points==null||source.points.Length<2||target.points==null||target.points.Length<2||
                (source.points[junctionPhysicalDirection>0?source.points.Length-1:0]-owner.Anchor).sqrMagnitude>.01f||
                (target.points[Direction>0?0:target.points.Length-1]-owner.Anchor).sqrMagnitude>.01f)return false;
            return owner.NodeId==node&&owner.Supports(source.NativeSourceWay,source.layer,source.bridge,source.tunnel)&&
                owner.Supports(target.NativeSourceWay,target.layer,target.bridge,target.tunnel)&&
                owner.Supports(road.NativeSourceWay,road.layer,road.bridge,road.tunnel);
        }
        bool JunctionPavingPointHeight(Vector3 point,out float height)
        {
            height=0;var region=Route.Region;var target=networkRoad;
            return target!=null&&region.NativeWorld&&region.NativeWorld.TryJunctionPaving(point.x,point.z,target.NativeSourceWay,target.layer,target.bridge,target.tunnel,out var patch,out height)&&JunctionPavingOwner(patch,target);
        }
        // Closest-road projection may select a different arm on shared asphalt.
        // Bind that arm to the SAME real source node; never borrow a nearby deck
        // or whole connected road. Physical nearest owned asphalt remains required.
        bool JunctionSharedArmOwner(GeoRoad road,Vector3 point)
        {
            var source=junctionPhysicalSource;var target=networkRoad;
            if(source==null||target==null||road==null)return false;
            // A rejected alias of either selected road cannot evade its stricter
            // identity/geometry proof by posing as a third junction arm.
            if(road.id==source.id||road.id==target.id||
               (!string.IsNullOrEmpty(road.NativeSourceWay)&&(road.NativeSourceWay==source.NativeSourceWay||road.NativeSourceWay==target.NativeSourceWay)))return false;
            if(source.layer!=target.layer||source.bridge!=target.bridge||source.tunnel!=target.tunnel||
               road.layer!=target.layer||road.bridge!=target.bridge||road.tunnel!=target.tunnel)return false;
            string node=junctionPhysicalDirection>0?source.end:source.start;
            if(string.IsNullOrEmpty(node)||node!=(Direction>0?target.start:target.end))return false;
            bool start=road.start==node,end=road.end==node;if(start==end)return false;
            bool member=false;foreach(var candidate in Route.Region.RoadsAtJunction(node))if(ReferenceEquals(candidate,road)){member=true;break;}
            if(!member)return false;
            var anchor=source.points[junctionPhysicalDirection>0?source.points.Length-1:0];
            var targetNode=target.points[Direction>0?0:target.points.Length-1];var thirdNode=road.points[start?0:road.points.Length-1];
            if((anchor-targetNode).sqrMagnitude>.01f||(anchor-thirdNode).sqrMagnitude>.01f)return false;
            var delta=point-anchor;if(delta.x*delta.x+delta.z*delta.z>64)return false;
            if(JunctionRibbonClaim(source,point,true,0)||JunctionRibbonClaim(target,point,true,0))return true;
            // Intersection of the two node cross-sections, bounded by BOTH
            // running widths, covers the genuine junction corner. Parallel arms
            // cannot use this to extend an arbitrary source-end cap.
            float a=junctionPhysicalDirection>0?source.length:0,b=Direction>0?0:target.length;
            Route.Region.RoadPoint(source,a,out var sf);Route.Region.RoadPoint(target,b,out var tf);
            sf.y=tf.y=0;
            return Mathf.Abs(Vector3.Dot(sf.normalized,tf.normalized))<.98f&&
                JunctionRibbonClaim(source,point,false,a)&&JunctionRibbonClaim(target,point,false,b);
        }
        bool JunctionRibbonClaim(GeoRoad road,Vector3 point,bool finite,float nodeStation)
        {
            var region=Route.Region;float station=finite?region.RoadProgress(road,point):nodeStation;
            var centre=region.RoadPoint(road,station,out var tangent);var delta=point-centre;tangent.y=0;tangent.Normalize();
            if(finite&&((station<=.0001f&&Vector3.Dot(delta,tangent)<-.001f)||
                (station>=road.length-.0001f&&Vector3.Dot(delta,tangent)>.001f)))return false;
            var frame=TrafficLaneGeometry.Frame(road,station);frame.y=0;if(frame.sqrMagnitude<.5f)return false;
            float offset=Vector3.Dot(delta,frame)/frame.sqrMagnitude;
            float half=(road.NativeTravelWidth>0?road.NativeTravelWidth:road.width)*.5f,left=-half,right=half;
            if(LaneProfile.Has(road)){var section=LaneProfile.At(road,station);left=section.Left;right=section.Right;}
            return offset>=left&&offset<=right&&Mathf.Abs(region.RoadSurfaceHeightForRoad(road,point.x,point.z)-(point.y-Rest(Vector3.zero).y))<=.12f;
        }
    }
}
