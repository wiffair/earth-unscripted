using System.Collections.Generic;
using UnityEngine;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        Map bridgePathMatchMap;
        readonly Dictionary<Feature,Feature> bridgePathRoads=new Dictionary<Feature,Feature>();
        static bool NearestBridgePoint(Feature road,Vector3 point,out Vector3 nearest,out Vector3 tangent,out float distance)
        {
            nearest=point;tangent=Vector3.forward;distance=float.PositiveInfinity;
            for(int i=1;i<road.points.Length;i++)
            {
                var a=road.points[i-1];var delta=road.points[i]-a;float square=delta.x*delta.x+delta.z*delta.z;if(square<1e-8f)continue;
                float t=Mathf.Clamp01(((point.x-a.x)*delta.x+(point.z-a.z)*delta.z)/square);var at=a+delta*t;
                float gap=(at.x-point.x)*(at.x-point.x)+(at.z-point.z)*(at.z-point.z);
                if(gap>=distance)continue;distance=gap;nearest=at;tangent=Vector3.ProjectOnPlane(delta,Vector3.up).normalized;
            }
            distance=Mathf.Sqrt(distance);return !float.IsInfinity(distance);
        }
        Feature SharedBridgeRoad(Feature pathOwner)
        {
            var source=workingMap??map;if(source==null||pathOwner==null)return null;
            if(bridgePathMatchMap!=source){bridgePathMatchMap=source;bridgePathRoads.Clear();}
            if(bridgePathRoads.TryGetValue(pathOwner,out var existing))return existing;
            var best=ProducedSharedBridgeRoad(source,pathOwner);bridgePathRoads[pathOwner]=best;return best;
        }
        Vector3 BridgeSurfacePoint(Feature owner,Vector3 point)=>ProducedBridgeSurfacePoint(RuntimeStructuralContext(),owner,point);
        void BridgeDeckBox(Batch batch,Feature owner,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float half,float bottom,float top)=>ProducedBridgeDeckBox(RuntimeStructuralContext(),StructuralSink.ForBatch(batch),owner,a,b,sideA,sideB,half,bottom,top);
    }
}
