using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Only same-level asphalt excludes pavement. Footbridges and underpasses
        // remain independent. Trim source connectivity lines at the kerb rather
        // than extruding a pavement ribbon to the carriageway centre node.
        bool PathSharesRoadLevel(Feature owner,Feature road)=>ProducedPathSharesRoadLevel(RuntimeStructuralContext(),owner,road);

        bool InsideRoad(Vector3 point,Feature pathOwner=null)=>ProducedInsideRoad(RuntimeStructuralContext(),point,pathOwner);

        Vector3 OutsideRoad(Vector3 point,Feature pathOwner=null)=>ProducedOutsideRoad(RuntimeStructuralContext(),point,pathOwner);

        void FootpathStrip(Batch batch,Feature owner,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float halfWidth)
        {
            bool ground=IsGroundPath(owner);
            FootpathLayout(a,b,sideA,sideB,halfWidth,ground,p=>InsideRoad(p,owner),p=>OutsideRoad(p,owner),
                (first,last,right,left)=>{if(ground)GroundedPathQuad(batch,owner,first,last,right,left);else batch.Quad(BridgeSurfacePoint(owner,first),BridgeSurfacePoint(owner,last),BridgeSurfacePoint(owner,right),BridgeSurfacePoint(owner,left));});
        }

        static float CrossXZ(Vector3 a,Vector3 b,Vector3 c)=>(b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x);
        static bool InTriangle(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            float first=CrossXZ(a,b,p),second=CrossXZ(b,c,p),third=CrossXZ(c,a,p);
            return (first>=-.0001f && second>=-.0001f && third>=-.0001f)||(first<=.0001f && second<=.0001f && third<=.0001f);
        }

        BuildingWork CaptureBuilding(Building house)
        {
            if(house.underground)return null;
            var points=new List<Vector3>();
            foreach(var point in house.points)
                if(points.Count==0 || Vector2.Distance(new Vector2(points.Last().x,points.Last().z),new Vector2(point.x,point.z))>.02f)points.Add(point);
            if(points.Count>2 && Vector2.Distance(new Vector2(points[0].x,points[0].z),new Vector2(points.Last().x,points.Last().z))<.02f)points.RemoveAt(points.Count-1);
            if(points.Count<3)return null;
            float foundation=house.minHeight>0?house.points.Average(point=>point.y)+house.minHeight:points.Min(point=>Ground(point.x,point.z))-.2f;
            if(house.layer>0 && house.kind=="train_station" && house.minHeight<=0)foundation=StationClearanceFloor(points,foundation);
            float roofHeight=Mathf.Max(foundation+.3f,points.Select(point=>RawHeight(point.x,point.z)).Average()+house.height);
            if(house.layer>0 && house.kind=="train_station")roofHeight=Mathf.Max(roofHeight,foundation+.6f);
            return new BuildingWork{house=house,points=points,foundation=foundation,roofHeight=roofHeight,spatial=spatialByMap[workingMap],audit=EarthUnscripted.SinglePlayerBeta.VerificationOutput!=null};
        }
        void CompileBuilding(BuildingWork work,Batch walls,Batch roofs,BuildingWorkStats stats)
        {
            var house=work.house;var points=work.points;float foundation=work.foundation,roofHeight=work.roofHeight;
            var roadClearFootprints=BuildingRoadSpace(house,points,foundation,roofHeight+Mathf.Max(0,house.roofHeight),work.spatial,stats,work.audit);
            // One polygon producer handles convex/concave outlines, holes and
            // road-trimmed fragments. The old flat-ear/fan paths could silently
            // leave a partial cap, and concave mapped pitched roofs became flat.
            if(roadClearFootprints==null)
            {
                var outline=new Clipper2Lib.PathD(points.Select(p=>new Clipper2Lib.PointD(p.x,p.z)));
                if(Clipper2Lib.Clipper.Area(outline)<0)outline.Reverse();
                roadClearFootprints=new Clipper2Lib.PathsD{outline};
            }
            ClippedBuilding(house,points,roadClearFootprints,foundation,roofHeight,walls,roofs,stats);
        }

        static bool TryPitchedRoof(List<Vector3> points,Building house,out Vector3 side,out float min,out float max)
        {
            side=Vector3.right;min=max=0;
            if(house.roofShape!="gabled" && house.roofShape!="pitched")return false;
            float longest=0;Vector3 axis=Vector3.forward;
            for(int i=0;i<points.Count;i++)
            {
                var edge=Vector3.ProjectOnPlane(points[(i+1)%points.Count]-points[i],Vector3.up);
                if(edge.sqrMagnitude>longest){longest=edge.sqrMagnitude;axis=edge.normalized;}
            }
            side=Vector3.Cross(Vector3.up,axis);var roofSide=side;min=points.Min(point=>Vector3.Dot(point,roofSide));max=points.Max(point=>Vector3.Dot(point,roofSide));
            return max-min>2 && max-min<40;
        }
    }
}
